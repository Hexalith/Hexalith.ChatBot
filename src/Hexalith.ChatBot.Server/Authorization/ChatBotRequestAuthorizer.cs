using System.Text.Json;

using Hexalith.ChatBot.Contracts.Commands;
using Hexalith.ChatBot.Contracts.Enums;
using Hexalith.ChatBot.Contracts.Identities;
using Hexalith.ChatBot.Server.Authentication;
using Hexalith.ChatBot.Server.Audit;
using Hexalith.ChatBot.Server.Gateway;
using Hexalith.ChatBot.Server.Gateway.Stages;
using Hexalith.ChatBot.Server.Queries;

namespace Hexalith.ChatBot.Server.Authorization;

/// <summary>Authorizes exact operations against current owner evidence before any protected access.</summary>
internal sealed class ChatBotRequestAuthorizer(ChatBotAuthorityCatalog catalog, IChatBotOwnerAuthorityProvider owners, ISystemClock clock, ServiceClientGrantProjectionCache grants, ILogger<ChatBotRequestAuthorizer>? logger = null)
{
    private const int MaxDistinctOwnerReferences = 32;
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);
    /// <summary>Recognizes only operations covered by the closed catalog.</summary>
    public bool IsKnownOperation(string operation, bool isQuery) => catalog.Find(operation, isQuery) is not null;

    /// <summary>Checks retained authority immediately before protected effects or disclosure.</summary>
    public bool IsCurrent(ChatBotAuthorityPrincipal principal) => principal.IsCurrent(clock.UtcNow);

    /// <summary>Revalidates the stored, owner-verified scope before revealing either a receipt or a conflict.</summary>
    internal async ValueTask<bool> AuthorizeReceiptScopeAsync(ChatBotAuthorityPrincipal submitted, string operation,
        IReadOnlyList<ChatBotOwnerAuthorityRequest> scope, CancellationToken cancellationToken)
    {
        ChatBotRequestContext context = submitted.Context;
        ChatBotAuthorityRequirement? row = catalog.Find(operation, false);
        if (!IsCurrent(submitted) || row is null || scope.Count is 0 or > 100 ||
            !HasValidReceiptScopeRequests(scope, row, context, operation) ||
            operation is not (nameof(GrantChatBotAuthority) or nameof(RevokeChatBotAuthority)) &&
                !scope.Any(request => request.PrincipalId == context.SubjectId && request is { Owner: "ChatBot" } && request.Authority != "service-grant") ||
            RequiresCallerProjectScope(row, operation) && !scope.Any(request => request.PrincipalId == context.SubjectId && request.Owner == "Projects") ||
            (!context.IsMachine || row.RequiresParties) && !scope.Any(request => request.PrincipalId == context.SubjectId && request.Owner == "Parties" && request.ResourceId == context.SubjectId) ||
            row.AdminScope is not null && (context.IsMachine ||
                !scope.Any(request => request.PrincipalId == context.SubjectId && request.Owner == "ChatBot" && request.Authority == $"admin:{row.AdminScope}") ||
                !scope.Any(request => request.PrincipalId == context.SubjectId && request.Owner == "Tenants")) ||
            operation is (nameof(GrantChatBotAuthority) or nameof(RevokeChatBotAuthority)) &&
                !scope.Any(request => request.PrincipalId == context.SubjectId && request.Owner == "Tenants"))
        {
            return false;
        }

        DateTimeOffset started = clock.UtcNow;
        List<(ChatBotOwnerAuthorityEvidence Evidence, DateTimeOffset Started)> validated = [];
        foreach (ChatBotOwnerAuthorityRequest stored in scope.Distinct())
        {
            if (!IsCurrent(submitted)) { return false; }
            if (stored.Authority == "service-grant") { continue; }
            ChatBotOwnerAuthorityRequest request = stored with { Origin = context.Origin };
            ChatBotOwnerAuthorityEvidence? evidence = await GetEvidenceAsync(request, started, cancellationToken).ConfigureAwait(false);
            if (evidence is null)
            {
                return false;
            }
            validated.Add((evidence, started));
        }

        if (context.IsMachine && !(await ResolveServiceGrantResolutionCoreAsync(
            context, operation, false, true, cancellationToken, validated).ConfigureAwait(false)).IsResolved)
        {
            return false;
        }
        submitted.RetainValidatedEvidence(validated);
        if (!IsCurrent(submitted)) { return false; }
        if (operation is nameof(ScoreMailboxMessageAssociation) or nameof(ReprocessEmailAssociation) ||
            Association.AssociationDecisionInput.Supports(operation))
        {
            submitted.ScoringAuthorityReferences = [.. validated.Select(static item =>
                $"{item.Evidence.Request.Owner}:{item.Evidence.EvidenceId}:{item.Evidence.Version}").Distinct(StringComparer.Ordinal)];
        }

        return true;
    }

    private static bool SupportsSecondOwnerReceiptScope(string operation)
        => operation is nameof(GrantChatBotAuthority)
            or nameof(RevokeChatBotAuthority)
            or nameof(AssignTenantAdminRole)
            or nameof(SubmitMailboxConfigurationChange);

    private static bool HasValidReceiptScopeRequests(
        IReadOnlyList<ChatBotOwnerAuthorityRequest> scope,
        ChatBotAuthorityRequirement row,
        ChatBotRequestContext context,
        string operation)
    {
        HashSet<string> secondOwners = new(StringComparer.Ordinal);
        foreach (ChatBotOwnerAuthorityRequest request in scope)
        {
            if (request is null ||
                request.TenantId != context.TenantId ||
                request.Operation != operation ||
                request.ActorClass != context.ActorClass ||
                !Enum.IsDefined(request.Origin) ||
                !request.RequireCurrent ||
                !AuditMetadata.IsSafeStableIdentifier(request.ResourceId) ||
                request.ResourceId == "*" ||
                !IsExpectedReceiptAuthority(request, row, context))
            {
                return false;
            }

            if (string.Equals(request.PrincipalId, context.SubjectId, StringComparison.Ordinal))
            {
                continue;
            }

            if (context.IsMachine ||
                !string.Equals(context.ActorClass, "human", StringComparison.Ordinal) ||
                !SupportsSecondOwnerReceiptScope(operation) ||
                !IsSafeGovernancePrincipal(request.PrincipalId) ||
                !((request.Owner == "Tenants" && request.Authority == "TenantOwner" && request.ResourceId == context.TenantId) ||
                  (request.Owner == "Parties" && request.Authority == "identity" && request.ResourceId == request.PrincipalId)))
            {
                return false;
            }

            secondOwners.Add(request.PrincipalId);
        }

        if (secondOwners.Count > 1)
        {
            return false;
        }

        foreach (string secondOwner in secondOwners)
        {
            bool hasTenantOwner = scope.Any(request =>
                string.Equals(request.PrincipalId, secondOwner, StringComparison.Ordinal) &&
                request.Owner == "Tenants" &&
                request.Authority == "TenantOwner" &&
                request.ResourceId == context.TenantId);
            bool hasPartyIdentity = scope.Any(request =>
                string.Equals(request.PrincipalId, secondOwner, StringComparison.Ordinal) &&
                request.Owner == "Parties" &&
                request.Authority == "identity" &&
                request.ResourceId == secondOwner);
            if (!hasTenantOwner || !hasPartyIdentity)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsExpectedReceiptAuthority(ChatBotOwnerAuthorityRequest request, ChatBotAuthorityRequirement row, ChatBotRequestContext context)
        => request.Owner switch
        {
            "ChatBot" when request.Authority == "service-grant" => context.IsMachine && request.ResourceId == context.ServiceClientId,
            "ChatBot" => request.Authority == "operation" || row.AdminScope is not null && request.Authority == $"admin:{row.AdminScope}",
            "Parties" => request.Authority == "identity",
            "Projects" => request.Authority == "project",
            "Tenants" => request.Authority == "TenantOwner" && request.ResourceId == context.TenantId,
            _ => false,
        };

    /// <summary>Collects current project evidence and jointly validates its complete set before disclosure.</summary>
    public ValueTask<bool> HasProjectAuthoritiesAsync(ChatBotRequestContext context, IEnumerable<string> projects, string operation,
        CancellationToken cancellationToken, ChatBotAuthorityPrincipal? principal = null)
        => HasProjectAuthoritiesCoreAsync(context, projects, operation, isQuery: true, cancellationToken, principal);

    /// <summary>Revalidates the original decision command's Project grants before replay or conflict disclosure.</summary>
    internal ValueTask<bool> HasDecisionProjectAuthoritiesAsync(ChatBotAuthorityPrincipal principal,
        IEnumerable<string> projects, string operation, CancellationToken cancellationToken)
        => HasProjectAuthoritiesCoreAsync(principal.Context, projects, operation, isQuery: false, cancellationToken, principal);

    /// <summary>Refreshes all admitted grants plus intake and policy-derived Project scopes at submission.</summary>
    internal async ValueTask<bool> RefreshAssociationAsync(ChatBotAuthorityPrincipal principal, string associationId,
        string intakeId, IEnumerable<string> projects, CancellationToken token, string operation = nameof(ScoreMailboxMessageAssociation))
    {
        if (!principal.ReceiptScope.Any(scope => scope is { Owner: "ChatBot", Authority: "operation" } &&
            scope.ResourceId == associationId && scope.Operation == operation))
        {
            return false;
        }

        ChatBotOwnerAuthorityRequest[] scope = [
            .. principal.ReceiptScope,
            Request(principal.Context, "ChatBot", intakeId, operation, "operation", true),
            .. projects.Distinct(StringComparer.Ordinal).Select(project =>
                Request(principal.Context, "Projects", project, operation, "project", true)),
        ];
        scope = scope.Distinct().ToArray();
        if (!await AuthorizeReceiptScopeAsync(principal, operation, scope, token).ConfigureAwait(false))
        {
            return false;
        }

        principal.ScoringReceiptScope = scope;
        return true;
    }

    /// <summary>Checks the owner-bound scope before authorizing a scoring receipt replay.</summary>
    internal static bool MatchesScoringScope(object payload, IReadOnlyList<ChatBotOwnerAuthorityRequest> scope, string? scopeDigest)
    {
        if (scopeDigest is null || Association.AssociationRoutingAudit.Digest(scope) != scopeDigest) { return false; }
        var command = payload as ScoreMailboxMessageAssociation ??
            JsonSerializer.SerializeToElement(payload, _jsonOptions).Deserialize<ScoreMailboxMessageAssociation>(_jsonOptions);
        return command is not null && command.AssociationId != command.IntakeId &&
            scope.Any(item => item is { Owner: "ChatBot", Authority: "operation" } && item.ResourceId == command.AssociationId) &&
            scope.Any(item => item is { Owner: "ChatBot", Authority: "operation" } && item.ResourceId == command.IntakeId) &&
            scope.Any(item => item is { Owner: "Projects", Authority: "project" });
    }

    /// <summary>Retains current Projects owner authority for exact targets derived from a verified association policy.</summary>
    internal ValueTask<bool> HasAssociationRuleProjectAuthoritiesAsync(
        ChatBotAuthorityPrincipal principal, IEnumerable<string> projects, CancellationToken cancellationToken)
        => HasProjectAuthoritiesCoreAsync(principal.Context, projects, nameof(ScoreMailboxMessageAssociation),
            isQuery: false, cancellationToken, principal);

    private async ValueTask<bool> HasProjectAuthoritiesCoreAsync(ChatBotRequestContext context, IEnumerable<string> projects,
        string operation, bool isQuery, CancellationToken cancellationToken, ChatBotAuthorityPrincipal? principal)
    {
        string[] exactProjects = projects.Distinct(StringComparer.Ordinal).Take(MaxDistinctOwnerReferences + 1).ToArray();
        if (context.TenantId is null || exactProjects.Length is 0 or > MaxDistinctOwnerReferences ||
            exactProjects.Any(static project => !AuditMetadata.IsSafeStableIdentifier(project) || project == "*") ||
            catalog.Find(operation, isQuery) is null)
        {
            return false;
        }

        DateTimeOffset started = clock.UtcNow;
        List<ChatBotOwnerAuthorityEvidence> evidence = [];
        foreach (string project in exactProjects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (principal is not null && !IsCurrent(principal)) { return false; }
            ChatBotOwnerAuthorityEvidence? current = await GetEvidenceAsync(Request(context, "Projects", project, operation, "project", true), started, cancellationToken).ConfigureAwait(false);
            if (current is null) { return false; }
            evidence.Add(current);
        }

        cancellationToken.ThrowIfCancellationRequested();
        DateTimeOffset decidedAt = clock.UtcNow;
        bool allowed = (principal is null || IsCurrent(principal)) && evidence.All(item => ValidateEvidence(item, item.Request, started, decidedAt));
        if (allowed) { principal?.RetainValidatedEvidence(evidence.Select(item => (item, started))); }
        return allowed;
    }

    /// <summary>Reads exact tenant-owned participation policy, separate from actor and Project grants.</summary>
    internal async ValueTask<ChatBotOwnerAuthorityEvidence?> ReadParticipantPolicyAsync(
        ChatBotAuthorityPrincipal principal, string operation, string intakeId, string authority,
        CancellationToken cancellationToken)
    {
        if (!IsCurrent(principal) || principal.Context.TenantId is null ||
            !MailboxMessageIntakeId.TryParse(intakeId, out MailboxMessageIntakeId parsed) || parsed.Value != intakeId ||
            authority is not ("participant-resolution-policy" or "email-only-participation") ||
            catalog.Find(operation, false) is null && catalog.Find(operation, true) is null)
        {
            return null;
        }

        DateTimeOffset started = clock.UtcNow;
        ChatBotOwnerAuthorityEvidence? evidence = await GetEvidenceAsync(
            Request(principal.Context, "Tenants", intakeId, operation, authority, true), started, cancellationToken).ConfigureAwait(false);
        if (evidence is null || evidence.Version == "unavailable" || !IsCurrent(principal)) { return null; }
        principal.RetainValidatedEvidence([(evidence, started)]);
        return evidence;
    }

    internal Task<bool> HasQueueResourceAuthoritiesAsync(ChatBotAuthorityPrincipal principal, string[] resources, string operation, CancellationToken token)
        => HasOperationResourceAuthoritiesAsync(principal, resources, operation, token);

    /// <summary>Revalidates ChatBot operation authority (and machine service grant) for a differing original decision command.</summary>
    internal async ValueTask<bool> HasDecisionOperationAuthoritiesAsync(
        ChatBotAuthorityPrincipal principal, string[] resources, string operation, CancellationToken token)
    {
        if (catalog.Find(operation, false) is not { } row || (row.RequiresHuman && principal.Context.ActorClass != "human"))
        {
            return false;
        }

        if (!await HasOperationResourceAuthoritiesAsync(principal, resources, operation, token).ConfigureAwait(false))
        {
            return false;
        }

        if (principal.Context.IsMachine)
        {
            List<(ChatBotOwnerAuthorityEvidence Evidence, DateTimeOffset Started)> grantEvidence = [];
            if (!(await ResolveServiceGrantResolutionCoreAsync(
                principal.Context, operation, false, true, token, grantEvidence).ConfigureAwait(false)).IsResolved)
            {
                return false;
            }

            principal.RetainValidatedEvidence(grantEvidence);
        }

        return IsCurrent(principal);
    }

    /// <summary>Collects exact ChatBot operation-resource evidence and retains its authority windows.</summary>
    internal async Task<bool> HasOperationResourceAuthoritiesAsync(ChatBotAuthorityPrincipal principal, string[] resources, string operation, CancellationToken token)
    {
        if (resources.Length is 0 or > MaxDistinctOwnerReferences) { return false; }
        DateTimeOffset started = clock.UtcNow;
        foreach (string resource in resources)
        {
            if (!IsCurrent(principal) || !AuditMetadata.IsSafeStableIdentifier(resource) || resource == "*") { return false; }
            var evidence = await GetEvidenceAsync(Request(principal.Context, "ChatBot", resource, operation, "operation", true), started, token).ConfigureAwait(false);
            if (evidence is null) { return false; }
            principal.RetainValidatedEvidence([(evidence, started)]);
        }
        return IsCurrent(principal);
    }

    /// <summary>Checks the closed operation row and every bound owner scope.</summary>
    public async ValueTask<ChatBotAuthorityDecision> AuthorizeAsync(ChatBotRequestContext context, string operation, bool isQuery, object? payload, CancellationToken cancellationToken, string? fallbackAggregateId = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ChatBotAuthorityRequirement? row = catalog.Find(operation, isQuery);
        if (row is null || context.TenantId is null)
        {
            return Denied(operation);
        }

        if ((row.RequiresHuman && context.ActorClass != "human") || (context.IsMachine && row.AdminScope is not null) ||
            Association.AssociationDecisionInput.Supports(operation) &&
                (!Association.AssociationDecisionInput.Permitted(operation, context.ActorClass, ChatBotSurfaceOrigins.ToWireValue(context.Origin)) ||
                 context.ActorClass == "human" && context.Principal.Identities.Where(identity => identity.IsAuthenticated)
                    .SelectMany(identity => identity.FindAll("eventstore:surface")).ToArray() is not [{ Type: "eventstore:surface", Value: "ui" }]))
        {
            return Denied(operation);
        }

        JsonElement json;
        try
        {
            json = payload is JsonElement element ? element : JsonSerializer.SerializeToElement(payload, _jsonOptions);
        }
        catch (JsonException)
        {
            return Denied(operation);
        }

        if (json.ValueKind != JsonValueKind.Object || !ValidTenantTargets(json, context.TenantId))
        {
            return Denied(operation);
        }

        if (!isQuery && operation is (nameof(GrantChatBotAuthority) or nameof(RevokeChatBotAuthority)))
        {
            return await AuthorizeGrantChangeAsync(context, operation, json, cancellationToken).ConfigureAwait(false);
        }

        string? resource = row.ResourceProperty is null ? context.TenantId : ReadString(json, row.ResourceProperty);
        if (!AuditMetadata.IsSafeStableIdentifier(resource) || resource == "*")
        {
            return Denied(operation);
        }

        DateTimeOffset started = clock.UtcNow;
        List<string> references = [];
        List<(ChatBotOwnerAuthorityEvidence Evidence, DateTimeOffset Started)> collectedEvidence = [];
        List<string> projects = [];
        List<ChatBotOwnerAuthorityRequest> requests =
        [
            Request(context, "ChatBot", resource!, operation, row.AdminScope is null ? "operation" : $"admin:{row.AdminScope}", !isQuery),
        ];
        if (!isQuery && ChatBotCanonicalDispatchTarget.IsSupported(operation))
        {
            if (!ChatBotCanonicalDispatchTarget.TryResolve(operation, json, out string? target))
            {
                return Denied(operation);
            }

            if (!string.Equals(target, resource, StringComparison.Ordinal))
            {
                requests.Add(Request(context, "ChatBot", target!, operation, "operation", true));
            }
        }
        if (!isQuery && !ChatBotCanonicalDispatchTarget.IsSupported(operation) && fallbackAggregateId is not null)
        {
            if (!AuditMetadata.IsSafeStableIdentifier(fallbackAggregateId) || fallbackAggregateId == "*") { return Denied(operation); }
            if (!string.Equals(fallbackAggregateId, resource, StringComparison.Ordinal) || row.AdminScope is not null)
            {
                requests.Add(Request(context, "ChatBot", fallbackAggregateId, operation, "operation", true));
            }
        }
        if (operation == nameof(Hexalith.ChatBot.Contracts.Commands.RequestFailedWorkflowRetry))
        {
            string? failedEvent = ReadString(json, "FailedEventId");
            if (!AuditMetadata.IsSafeStableIdentifier(failedEvent) || failedEvent == "*")
            {
                return Denied(operation);
            }

            requests.Add(Request(context, "ChatBot", failedEvent!, operation, "operation", true));
        }

        if (row.AdminScope is not null)
        {
            requests.Add(Request(context, "Tenants", context.TenantId, operation, "TenantOwner", true));
        }

        bool participantWorkflow = operation is nameof(ResolveMailboxMessageParticipants) or
            nameof(MarkParticipantResolutionDisposition) or nameof(ResumeParticipantResolutionReview);
        if (participantWorkflow)
        {
            string? intakeId = ReadString(json, "IntakeId");
            string[] fields = operation switch
            {
                nameof(ResolveMailboxMessageParticipants) => ["ResolutionId", "IntakeId", "SourceMailboxId",
                    "SourceParticipants", "ResolvedParticipants", "UnresolvedParticipants", "ResolutionKernelVersion",
                    "ExpectedRevision", "SourceParticipantId", "ParticipantWorkflowId", "Observation"],
                nameof(MarkParticipantResolutionDisposition) => ["ResolutionId", "IntakeId", "ParticipantWorkflowId",
                    "SourceParticipantId", "ExpectedRevision", "Disposition", "Reason"],
                _ => ["ResolutionId", "IntakeId", "SourceMailboxId", "ParticipantWorkflowId", "SourceParticipantId",
                    "SuccessorWorkflowId", "ExpectedRevision", "Observation", "FreshEvidenceRef"],
            };
            var supplied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (json.EnumerateObject().Any(property => !supplied.Add(property.Name) ||
                !fields.Contains(property.Name, StringComparer.OrdinalIgnoreCase)))
            {
                return Denied(operation);
            }

            if (!MailboxMessageIntakeId.TryParse(intakeId, out MailboxMessageIntakeId intake) || intake.Value != intakeId ||
                !TryReadOptionalPropertyPresence(json, "Observation", out bool callerObserved) || callerObserved ||
                !TryReadOptionalPropertyPresence(json, "FreshEvidenceRef", out bool callerEvidence) || callerEvidence ||
                (operation == nameof(ResolveMailboxMessageParticipants) &&
                 (!TryReadOptionalInt64(json, "ExpectedRevision", out long? revision) || revision is < 0 ||
                  revision is > 0 && context.IsMachine ||
                  json.EnumerateObject().Any(static property =>
                     (property.Name.Equals("SourceParticipants", StringComparison.OrdinalIgnoreCase) ||
                      property.Name.Equals("ResolvedParticipants", StringComparison.OrdinalIgnoreCase) ||
                      property.Name.Equals("UnresolvedParticipants", StringComparison.OrdinalIgnoreCase)) &&
                     (property.Value.ValueKind != JsonValueKind.Array || property.Value.GetArrayLength() != 0)))))
            {
                return Denied(operation);
            }

            requests.Add(Request(context, "ChatBot", intakeId, operation, "operation", true));
        }

        if (Association.AssociationDecisionInput.Supports(operation))
        {
            string? sourceId = ReadString(json, "IntakeId");
            if (json.EnumerateObject().Any(static property =>
                    property.Name.Equals("DecisionAudit", StringComparison.OrdinalIgnoreCase) ||
                    property.Name.Equals("ReceivedSource", StringComparison.OrdinalIgnoreCase) ||
                    property.Name.Equals("RestoredPolicy", StringComparison.OrdinalIgnoreCase) ||
                    property.Name.Equals("RescoredSnapshot", StringComparison.OrdinalIgnoreCase)) ||
                !MailboxMessageIntakeId.TryParse(sourceId, out var intake) || intake.Value != sourceId)
            {
                return Denied(operation);
            }

            requests.Add(Request(context, "ChatBot", sourceId!, operation, "operation", true));
        }

        if (operation == nameof(ReprocessEmailAssociation))
        {
            string? sourceId = ReadString(json, "IntakeId");
            string? predecessorId = ReadString(json, "PredecessorAssociationId");
            bool hasUiSurfaceClaim = context.Principal.Identities.Where(static identity => identity.IsAuthenticated)
                .SelectMany(static identity => identity.FindAll("eventstore:surface")).ToArray()
                is [{ Type: "eventstore:surface", Value: "ui" }];
            if (context.ActorClass != "human" || context.Origin != ChatBotSurfaceOrigin.Ui || !hasUiSurfaceClaim ||
                json.EnumerateObject().Any(static property =>
                    property.Name.Equals("ReprocessProof", StringComparison.OrdinalIgnoreCase) ||
                    property.Name.Equals("DecisionAudit", StringComparison.OrdinalIgnoreCase)) ||
                !MailboxMessageIntakeId.TryParse(sourceId, out var intake) || intake.Value != sourceId ||
                !AssociationWorkflowId.TryParse(predecessorId, out var predecessor) || predecessor.Value != predecessorId)
            {
                return Denied(operation);
            }

            requests.Add(Request(context, "ChatBot", sourceId!, operation, "operation", true));
            requests.Add(Request(context, "ChatBot", predecessorId!, operation, "operation", true));
        }

        if (operation == nameof(RetryMailboxIntake))
        {
            string? sourceIntakeId = ReadString(json, "SourceIntakeId");
            if (!MailboxMessageIntakeId.TryParse(sourceIntakeId, out var sourceIntake) || sourceIntake.Value != sourceIntakeId)
            {
                return Denied(operation);
            }

            requests.Add(Request(context, "ChatBot", sourceIntakeId!, operation, "operation", true));
        }

        // Resolution workers use their separate machine grant and exact intake scope, not a fictional machine Party.
        // Preserve the established Parties requirements on other identity-bearing operations.
        bool projectBoundary = row.RequiresProject || operation == ChatBotReadQueryTypes.AssociationRoutingStatus ||
            !Association.AssociationDecisionInput.Supports(operation) &&
            json.EnumerateObject().Any(static property => property.Name.Equals("ProjectId", StringComparison.OrdinalIgnoreCase));
        if (!context.IsMachine || row.RequiresParties)
        {
            requests.Add(Request(context, "Parties", context.SubjectId, operation, "identity", !isQuery || projectBoundary));
        }

        // Scoring replaces the caller's result. It cannot confer resource authority.
        string? ignoredOwnerReferenceProperty = operation == nameof(ScoreMailboxMessageAssociation) ? "Result" : null;
        if (operation == nameof(AssociateEmailToProject))
        {
            // Confirmation declares only a single selected ProjectId; ignore unmapped project-reference properties.
            if (ReadString(json, "ProjectId") is { } selectedProject)
            {
                projects.Add(selectedProject);
            }
        }
        else if (operation == nameof(CorrectEmailProjectAssociation))
        {
            // Correction requires current authority on both the source and destination Projects.
            string? priorProject = ReadString(json, "PriorProjectId");
            string? targetProject = ReadString(json, "TargetProjectId");
            if (string.IsNullOrWhiteSpace(priorProject) || string.IsNullOrWhiteSpace(targetProject))
            {
                return Denied(operation);
            }

            projects.Add(priorProject);
            projects.Add(targetProject);
        }
        else if (!Association.AssociationDecisionInput.Supports(operation))
        {
            CollectReferences(json, ["ProjectId", "ProjectRef", "TargetProjectId", "PriorProjectId", "ProjectScopeRef", "ProjectIds", "ProjectRefs", "ProjectScopeRefs"], projects, ignoredRootProperty: ignoredOwnerReferenceProperty);
            List<string> affectedResources = [];
            CollectReferences(json, ["AffectedResourceReferences"], affectedResources, ignoredRootProperty: ignoredOwnerReferenceProperty);
            projects.AddRange(affectedResources.Where(static reference => reference.StartsWith("project:", StringComparison.Ordinal))
                .Select(static reference => reference["project:".Length..]));
        }
        if (RequiresCallerProjectScope(row, operation) && projects.Count == 0)
        {
            return Denied(operation);
        }

        if (projects.Any(static project => !AuditMetadata.IsSafeStableIdentifier(project) || project == "*"))
        {
            return Denied(operation);
        }

        string[] exactProjectReferences = projects.Distinct(StringComparer.Ordinal).Take(MaxDistinctOwnerReferences + 1).ToArray();
        if (exactProjectReferences.Length > MaxDistinctOwnerReferences)
        {
            return Denied(operation);
        }

        foreach (string project in exactProjectReferences)
        {
            requests.Add(Request(context, "Projects", project, operation, "project", true));
        }

        if (!isQuery && operation == nameof(AssignTenantAdminRole))
        {
            string? requesterRef = ReadString(json, "RequesterRef");
            string? approverRef = ReadString(json, "ApproverRef");
            if (!TryResolveTwoOwnerSecondPrincipal(context, requesterRef, approverRef, out string? secondOwner))
            {
                return Denied(operation);
            }

            if (TryReadOptionalInt64(json, "ExpectedRevision", out long? expectedRevision) && expectedRevision is < 0)
            {
                return Denied(operation);
            }

            requests.Add(RequestForPrincipal(context, secondOwner!, "Tenants", context.TenantId, operation, "TenantOwner", true));
            requests.Add(RequestForPrincipal(context, secondOwner!, "Parties", secondOwner!, operation, "identity", true));
        }

        if (!isQuery && operation == nameof(SubmitMailboxConfigurationChange))
        {
            if (!TryReadOptionalPropertyPresence(json, "ApproverRef", out bool hasApproverRef))
            {
                return Denied(operation);
            }

            if (hasApproverRef)
            {
                string? requesterRef = ReadString(json, "RequesterRef");
                string? approverRef = ReadString(json, "ApproverRef");
                if (!TryResolveTwoOwnerSecondPrincipal(context, requesterRef, approverRef, out string? secondOwner))
                {
                    return Denied(operation);
                }

                requests.Add(RequestForPrincipal(context, secondOwner!, "Tenants", context.TenantId, operation, "TenantOwner", true));
                requests.Add(RequestForPrincipal(context, secondOwner!, "Parties", secondOwner!, operation, "identity", true));
            }
        }

        {
            List<string> parties = [];
            CollectReferences(
                json,
                ["PartyId", "RequesterPartyId", "TargetActorId", "RequesterId", "SourceActorId", "RecipientRefs", "RecipientPartyIds", "RecipientPartyRefs", "RequesterRef", "ApproverRef", "ResolvedPartyRef", "RecipientReferences", "AssigneeRef", "ReviewerRef", "PreviousAssigneeRef"],
                parties,
                allowNullApproverRef: operation == nameof(SubmitMailboxConfigurationChange),
                ignoredRootProperty: ignoredOwnerReferenceProperty);
            string[] exactPartyReferences = parties.Distinct(StringComparer.Ordinal).Take(MaxDistinctOwnerReferences + 1).ToArray();
            if (exactPartyReferences.Length > MaxDistinctOwnerReferences)
            {
                return Denied(operation);
            }

            foreach (string party in exactPartyReferences)
            {
                if (!AuditMetadata.IsSafeStableIdentifier(party))
                {
                    return Denied(operation);
                }

                requests.Add(Request(context, "Parties", party, operation, "identity", !isQuery));
            }
        }

        foreach (ChatBotOwnerAuthorityRequest request in requests.Distinct())
        {
            ChatBotOwnerAuthorityEvidence? evidence = await GetEvidenceAsync(request, started, cancellationToken).ConfigureAwait(false);
            if (evidence is null)
            {
                return new ChatBotAuthorityDecision(null, operation switch
                {
                    nameof(Hexalith.ChatBot.Contracts.Commands.CorrectEmailProjectAssociation) when request.Owner == "Projects" => ChatBotAuthorizationReasonCodes.AssociationCorrectionTargetUnauthorized,
                    nameof(Hexalith.ChatBot.Contracts.Commands.CreateOutboundDraft) when request.Owner == "Projects" => Hexalith.ChatBot.Contracts.Messages.ChatBotDisabledActionReasons.InsufficientAuthority,
                    _ => Denied(operation).ReasonCode,
                }, []);
            }

            collectedEvidence.Add((evidence, started));
            references.Add($"{evidence.Request.Owner}:{evidence.EvidenceId}:{evidence.Version}");
        }

        if (context.IsMachine)
        {
            ServiceClientGrantResolution resolution = await ResolveServiceGrantResolutionCoreAsync(context, operation, isQuery, !isQuery || projectBoundary, cancellationToken, collectedEvidence).ConfigureAwait(false);
            if (!resolution.IsResolved)
            {
                return new ChatBotAuthorityDecision(null, resolution.ReasonCode, []);
            }

            if (resolution.Grant is { ClientClass: ServiceClientClass.MailboxIngestion } mailboxGrant)
            {
                string? mailboxId = ServiceClientGrantValidator.ExtractMailboxId(json);
                if (string.IsNullOrWhiteSpace(mailboxId) ||
                    !string.Equals(mailboxId, mailboxGrant.MailboxPatternRef, StringComparison.Ordinal))
                {
                    return new ChatBotAuthorityDecision(null, ChatBotAuthorizationReasonCodes.ServiceClientGrantUnderScoped, []);
                }
            }

            ChatBotOwnerAuthorityEvidence machineEvidence = collectedEvidence.Last().Evidence;
            references.Add($"{machineEvidence.Request.Owner}:{machineEvidence.EvidenceId}:{machineEvidence.Version}");
        }

        DateTimeOffset decidedAt = clock.UtcNow;
        if (collectedEvidence.Any(item => !ValidateEvidence(item.Evidence, item.Evidence.Request, item.Started, decidedAt) ||
            (item.Evidence.ServiceGrant is { } grant && (grant.ExpiresAt <= decidedAt || grants.IsRevoked(item.Evidence.Request, grant.GrantId) || grants.PredatesClientRevocation(item.Evidence)))))
        {
            return Denied(operation);
        }

        return new ChatBotAuthorityDecision(new ChatBotAuthorityPrincipal(context, row.AdminScope, projects, validatedEvidence: collectedEvidence, grants: grants), string.Empty, references.ToArray());
    }

    /// <summary>Resolves machine scope from current owner evidence; token grant claims cannot refresh it.</summary>
    public async ValueTask<ServiceClientGrant?> ResolveServiceGrantAsync(ChatBotRequestContext context, string operation, bool isQuery, bool requireCurrent, CancellationToken cancellationToken)
        => (await ResolveServiceGrantResolutionAsync(context, operation, isQuery, requireCurrent, cancellationToken).ConfigureAwait(false)).Grant;

    /// <summary>Retains the established safe grant denial codes while checking owner evidence.</summary>
    public ValueTask<ServiceClientGrantResolution> ResolveServiceGrantResolutionAsync(ChatBotRequestContext context, string operation, bool isQuery, bool requireCurrent, CancellationToken cancellationToken)
        => ResolveServiceGrantResolutionCoreAsync(context, operation, isQuery, requireCurrent, cancellationToken, null);

    private async ValueTask<ChatBotAuthorityDecision> AuthorizeGrantChangeAsync(ChatBotRequestContext context, string operation, JsonElement payload, CancellationToken cancellationToken)
    {
        if (context.IsMachine || context.TenantId is null ||
            !IsSafeGovernancePrincipal(ReadString(payload, "AuthorityKey")) ||
            !IsSafeGovernancePrincipal(ReadString(payload, "GrantId")))
        {
            return Denied(operation);
        }

        string? secondOwnerId = null;

        if (operation == nameof(GrantChatBotAuthority))
        {
            GrantChatBotAuthority? grant;
            try { grant = payload.Deserialize<GrantChatBotAuthority>(_jsonOptions); }
            catch (JsonException) { return Denied(operation); }
            if (grant is null ||
                !IsSafeGovernancePrincipal(grant.PrincipalId) ||
                !IsSafeGovernancePrincipal(grant.ResourceId) ||
                !IsSafeGovernancePrincipal(grant.Operation) ||
                !IsSafeGovernancePrincipal(grant.Authority) ||
                grant.ActorClass is not ("human" or "service" or "ai") ||
                !Enum.IsDefined(grant.Origin) ||
                grant.ExpectedRevision is < 0 ||
                (grant.PolicySnapshotId is not null && !IsSafeGovernancePrincipal(grant.PolicySnapshotId)) ||
                (grant.CorrelationId is not null && !IsSafeGovernancePrincipal(grant.CorrelationId)) ||
                (grant.ReasonCode is not null && !IsSafeGovernancePrincipal(grant.ReasonCode)) ||
                grant.AuthorityKey != ChatBotAuthorityGrantKey.For(context.TenantId, grant.PrincipalId,
                    grant.ResourceId, grant.Operation, grant.Authority, grant.ActorClass, grant.Origin))
            {
                return Denied(operation);
            }

            ChatBotAuthorityRequirement? target = catalog.Find(grant.Operation, false) ?? catalog.Find(grant.Operation, true);
            if (target is null || target.Operation is nameof(GrantChatBotAuthority) or nameof(RevokeChatBotAuthority) ||
                (target.AdminScope is not null && grant.ActorClass != "human") ||
                grant.Authority != (grant.ServiceGrant is null ? target.AdminScope is null ? "operation" : $"admin:{target.AdminScope}" : "service-grant") ||
                (grant.ServiceGrant is not null && (grant.ActorClass is not ("service" or "ai") ||
                    grant.ResourceId != grant.PrincipalId ||
                    grant.ServiceGrant.TenantId != context.TenantId ||
                    grant.ServiceGrant.ServiceClientId != grant.PrincipalId ||
                    grant.ServiceGrant.SurfaceOrigin != grant.Origin ||
                    grant.ServiceGrant.GrantId != grant.GrantId ||
                    grant.ServiceGrant.ExpiresAt != grant.ExpiresAt ||
                    grant.ServiceGrant.IsRevoked ||
                    !HasValidGrantMetadata(grant.ServiceGrant) || !HasValidGrantScopes(grant.ServiceGrant) ||
                    grant.ServiceGrant.AllowedCommandNames.Concat(grant.ServiceGrant.AllowedQueryNames).Count() != 1 ||
                    !(target.IsQuery ? grant.ServiceGrant.AllowedQueryNames : grant.ServiceGrant.AllowedCommandNames).Contains(grant.Operation, StringComparer.Ordinal))))
            {
                return Denied(operation);
            }

            if (grant.ServiceGrant is { ClientClass: ServiceClientClass.MailboxIngestion } mailboxGrant)
            {
                DateTimeOffset nowUtc = clock.UtcNow;
                if (!string.Equals(grant.ActorClass, "service", StringComparison.Ordinal) ||
                    grant.Origin != ChatBotSurfaceOrigin.Mailbox ||
                    mailboxGrant.SurfaceOrigin != ChatBotSurfaceOrigin.Mailbox ||
                    !string.Equals(grant.Operation, nameof(CaptureMailboxMessageIntake), StringComparison.Ordinal) ||
                    mailboxGrant.AllowedQueryNames.Count != 0 ||
                    mailboxGrant.AllowedCommandNames.Count != 1 ||
                    !string.Equals(mailboxGrant.AllowedCommandNames[0], nameof(CaptureMailboxMessageIntake), StringComparison.Ordinal) ||
                    mailboxGrant.DelegatedUserId is not null ||
                    !IsSafeGovernancePrincipal(mailboxGrant.MailboxPatternRef) ||
                    !MailboxIngestionClientPermissions.IsExactRequiredSet(mailboxGrant.GrantedPermissions) ||
                    grant.ExpiresAt <= nowUtc ||
                    grant.ExpiresAt > nowUtc.Add(MailboxIngestionClientPermissions.MaxGrantLifetime) ||
                    (mailboxGrant.PredecessorGrantId is not null &&
                        (string.Equals(mailboxGrant.PredecessorGrantId, mailboxGrant.GrantId, StringComparison.Ordinal) ||
                         mailboxGrant.RotationGeneration is null or < 2)) ||
                    (grant.PolicySnapshotId is not null && mailboxGrant.PolicySnapshotId is not null &&
                        !string.Equals(grant.PolicySnapshotId, mailboxGrant.PolicySnapshotId, StringComparison.Ordinal)))
                {
                    return Denied(operation);
                }
            }

            bool requiresTwoOwners = grant.Authority.StartsWith("admin:", StringComparison.Ordinal) ||
                grant.ServiceGrant?.ClientClass == ServiceClientClass.MailboxIngestion ||
                grant.InitiatorPrincipalId is not null ||
                grant.ApproverPrincipalId is not null ||
                grant.ServiceGrant?.InitiatorActorId is not null ||
                grant.ServiceGrant?.ApproverActorId is not null;

            if (requiresTwoOwners)
            {
                string initiatorId = grant.InitiatorPrincipalId ?? grant.ServiceGrant?.InitiatorActorId ?? context.SubjectId;
                string? approverId = grant.ApproverPrincipalId ?? grant.ServiceGrant?.ApproverActorId;
                if (!TryResolveTwoOwnerSecondPrincipal(context, initiatorId, approverId, out secondOwnerId) ||
                    (grant.ServiceGrant?.InitiatorActorId is not null && !string.Equals(grant.ServiceGrant.InitiatorActorId, initiatorId, StringComparison.Ordinal)) ||
                    (grant.ServiceGrant?.ApproverActorId is not null && !string.Equals(grant.ServiceGrant.ApproverActorId, approverId, StringComparison.Ordinal)))
                {
                    return Denied(operation);
                }
            }
        }
        else if (operation == nameof(RevokeChatBotAuthority))
        {
            RevokeChatBotAuthority? revoke;
            try { revoke = payload.Deserialize<RevokeChatBotAuthority>(_jsonOptions); }
            catch (JsonException) { return Denied(operation); }
            if (revoke is null ||
                revoke.ExpectedRevision is < 0 ||
                (revoke.PolicySnapshotId is not null && !IsSafeGovernancePrincipal(revoke.PolicySnapshotId)) ||
                (revoke.CorrelationId is not null && !IsSafeGovernancePrincipal(revoke.CorrelationId)) ||
                (revoke.ReasonCode is not null && !IsSafeGovernancePrincipal(revoke.ReasonCode)) ||
                (revoke.PrincipalId is not null && !IsSafeGovernancePrincipal(revoke.PrincipalId)) ||
                (revoke.MailboxPatternRef is not null && !IsSafeGovernancePrincipal(revoke.MailboxPatternRef)) ||
                (revoke.GrantedPermissions is not null && !revoke.GrantedPermissions.All(IsSafeGovernancePrincipal)) ||
                (revoke.ExpiresAt is { } expiresAt && expiresAt.Offset != TimeSpan.Zero))
            {
                return Denied(operation);
            }

            if (revoke.InitiatorPrincipalId is not null || revoke.ApproverPrincipalId is not null)
            {
                string initiatorId = revoke.InitiatorPrincipalId ?? context.SubjectId;
                if (!TryResolveTwoOwnerSecondPrincipal(context, initiatorId, revoke.ApproverPrincipalId, out secondOwnerId))
                {
                    return Denied(operation);
                }
            }
        }

        DateTimeOffset started = clock.UtcNow;
        List<ChatBotOwnerAuthorityRequest> requests =
        [
            Request(context, "Tenants", context.TenantId, operation, "TenantOwner", true),
            Request(context, "Parties", context.SubjectId, operation, "identity", true),
        ];
        if (secondOwnerId is not null)
        {
            requests.Add(RequestForPrincipal(context, secondOwnerId, "Tenants", context.TenantId, operation, "TenantOwner", true));
            requests.Add(RequestForPrincipal(context, secondOwnerId, "Parties", secondOwnerId, operation, "identity", true));
        }

        List<(ChatBotOwnerAuthorityEvidence Evidence, DateTimeOffset Started)> evidence = [];
        foreach (ChatBotOwnerAuthorityRequest request in requests.Distinct())
        {
            ChatBotOwnerAuthorityEvidence? current = await GetEvidenceAsync(request, started, cancellationToken).ConfigureAwait(false);
            if (current is null)
            {
                return Denied(operation);
            }
            evidence.Add((current, started));
        }

        DateTimeOffset decidedAt = clock.UtcNow;
        if (evidence.Any(item => !ValidateEvidence(item.Evidence, item.Evidence.Request, item.Started, decidedAt)))
        {
            return Denied(operation);
        }

        return new ChatBotAuthorityDecision(new ChatBotAuthorityPrincipal(context, null, [], validatedEvidence: evidence, grants: grants),
            string.Empty, evidence.Select(item => $"{item.Evidence.Request.Owner}:{item.Evidence.EvidenceId}:{item.Evidence.Version}").ToArray());
    }

    private async ValueTask<ServiceClientGrantResolution> ResolveServiceGrantResolutionCoreAsync(ChatBotRequestContext context, string operation, bool isQuery, bool requireCurrent, CancellationToken cancellationToken,
        List<(ChatBotOwnerAuthorityEvidence Evidence, DateTimeOffset Started)>? collectedEvidence)
    {
        if (!context.IsMachine || context.TenantId is null || context.ServiceClientId is null)
        {
            return ServiceClientGrantResolution.Denied(ChatBotAuthorizationReasonCodes.ServiceClientGrantMissing);
        }

        if (catalog.Find(operation, isQuery) is { RequiresHuman: true })
        {
            return ServiceClientGrantResolution.Denied(ChatBotAuthorizationReasonCodes.ServiceClientGrantUnderScoped);
        }

        ChatBotOwnerAuthorityRequest request = Request(context, "ChatBot", context.ServiceClientId, operation, "service-grant", requireCurrent);
        ChatBotOwnerAuthorityEvidence? evidence = requireCurrent ? null : grants.TryGetEvidence(request);
        DateTimeOffset started = clock.UtcNow;
        evidence ??= await GetEvidenceAsync(request, started, cancellationToken).ConfigureAwait(false);
        ServiceClientGrant? grant = evidence?.ServiceGrant;
        if (evidence is null || grant is null || !ValidateEvidence(evidence, request, started, clock.UtcNow) ||
            grant.ServiceClientId != context.ServiceClientId || !HasValidGrantMetadata(grant))
        {
            return ServiceClientGrantResolution.Denied(ChatBotAuthorizationReasonCodes.ServiceClientGrantMissing);
        }

        if (grant.TenantId != context.TenantId)
        {
            return ServiceClientGrantResolution.Denied(ChatBotAuthorizationReasonCodes.ServiceClientGrantTenantMismatch);
        }

        if (grant.SurfaceOrigin != context.Origin)
        {
            return ServiceClientGrantResolution.Denied(ChatBotAuthorizationReasonCodes.ServiceClientWrongSurface);
        }

        if (grant.ClientClass == ServiceClientClass.MailboxIngestion)
        {
            if (grant.SurfaceOrigin != ChatBotSurfaceOrigin.Mailbox)
            {
                return ServiceClientGrantResolution.Denied(ChatBotAuthorizationReasonCodes.ServiceClientWrongSurface);
            }

            if (!string.Equals(context.ActorClass, "service", StringComparison.Ordinal))
            {
                return ServiceClientGrantResolution.Denied(ChatBotAuthorizationReasonCodes.ServiceClientGrantOverScoped);
            }
        }

        if (grant.ExpiresAt <= clock.UtcNow)
        {
            return ServiceClientGrantResolution.Denied(ChatBotAuthorizationReasonCodes.ServiceClientGrantExpired);
        }

        if (grant.ClientClass == ServiceClientClass.MailboxIngestion &&
            grant.ExpiresAt > clock.UtcNow.Add(MailboxIngestionClientPermissions.MaxGrantLifetime))
        {
            return ServiceClientGrantResolution.Denied(ChatBotAuthorizationReasonCodes.ServiceClientGrantOverScoped);
        }

        if (HasValidGrantScopes(grant) && (isQuery ? grant.AllowedQueryNames : grant.AllowedCommandNames).Contains(operation, StringComparer.Ordinal))
        {
            grants.ObserveAllowedEvidence(evidence);
        }
        if (grant.IsRevoked || grants.IsRevoked(request, grant.GrantId) || grants.PredatesClientRevocation(evidence))
        {
            return ServiceClientGrantResolution.Denied(ChatBotAuthorizationReasonCodes.ServiceClientGrantRevoked);
        }

        if (!HasValidGrantScopes(grant))
        {
            return ServiceClientGrantResolution.Denied(ChatBotAuthorizationReasonCodes.ServiceClientGrantOverScoped);
        }

        if (grant.ClientClass == ServiceClientClass.MailboxIngestion)
        {
            string? mailboxDenial = ValidateMailboxIngestionGrantScope(grant);
            if (mailboxDenial is not null)
            {
                return ServiceClientGrantResolution.Denied(mailboxDenial);
            }
        }

        if (!(isQuery ? grant.AllowedQueryNames : grant.AllowedCommandNames).Contains(operation, StringComparer.Ordinal))
        {
            return ServiceClientGrantResolution.Denied(ChatBotAuthorizationReasonCodes.ServiceClientGrantUnderScoped);
        }

        // Freeze the owner-proven lists so subsequent provider mutation cannot widen cached authority.
        grant = grant with
        {
            Scopes = Array.AsReadOnly(grant.Scopes.ToArray()),
            AllowedCommandNames = Array.AsReadOnly(grant.AllowedCommandNames.ToArray()),
            AllowedQueryNames = Array.AsReadOnly(grant.AllowedQueryNames.ToArray()),
            GrantedPermissions = grant.GrantedPermissions is null ? null : Array.AsReadOnly(grant.GrantedPermissions.ToArray()),
        };
        ChatBotOwnerAuthorityEvidence frozenEvidence = evidence with { ServiceGrant = grant };
        grants.Upsert(frozenEvidence);
        if (grants.IsRevoked(request, grant.GrantId) || grants.PredatesClientRevocation(frozenEvidence))
        {
            return ServiceClientGrantResolution.Denied(ChatBotAuthorizationReasonCodes.ServiceClientGrantRevoked);
        }

        collectedEvidence?.Add((frozenEvidence, started));
        return ServiceClientGrantResolution.Resolved(grant);
    }

    internal static string? ValidateMailboxIngestionGrantScope(ServiceClientGrant grant)
    {
        if (grant.DelegatedUserId is not null ||
            grant.AllowedQueryNames.Count > 0 ||
            grant.AllowedCommandNames.Any(static name => !string.Equals(name, nameof(CaptureMailboxMessageIntake), StringComparison.Ordinal)))
        {
            return ChatBotAuthorizationReasonCodes.ServiceClientGrantOverScoped;
        }

        if (!IsSafeGovernancePrincipal(grant.MailboxPatternRef))
        {
            return ChatBotAuthorizationReasonCodes.ServiceClientGrantOverScoped;
        }

        if (grant.GrantedPermissions is null || grant.GrantedPermissions.Count == 0)
        {
            return ChatBotAuthorizationReasonCodes.ServiceClientGrantUnderScoped;
        }

        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string permission in grant.GrantedPermissions)
        {
            if (!MailboxIngestionClientPermissions.IsAllowed(permission) || !seen.Add(permission))
            {
                return ChatBotAuthorizationReasonCodes.ServiceClientGrantOverScoped;
            }
        }

        if (seen.Count != MailboxIngestionClientPermissions.Required.Count)
        {
            return ChatBotAuthorizationReasonCodes.ServiceClientGrantUnderScoped;
        }

        return null;
    }

    private async ValueTask<ChatBotOwnerAuthorityEvidence?> GetEvidenceAsync(ChatBotOwnerAuthorityRequest request, DateTimeOffset started, CancellationToken cancellationToken)
    {
        ChatBotOwnerAuthorityEvidence? evidence;
        try
        {
            evidence = await owners.GetAuthorityAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            ChatBotAuthorityLog.OwnerUnavailable(logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<ChatBotRequestAuthorizer>.Instance, request.Owner, request.Operation, exception.GetType().Name);
            return null;
        }

        if ((evidence?.IsRevoked == true || evidence?.ServiceGrant?.IsRevoked == true) && request.Authority == "service-grant" && evidence!.Request == request &&
            IsValidEvidence(evidence! with { Request = evidence.Request with { RequireCurrent = false }, IsAllowed = true, IsRevoked = false }, request with { RequireCurrent = false }, started, clock.UtcNow) &&
            (evidence!.ServiceGrant is null || (evidence.ServiceGrant.TenantId == request.TenantId &&
                evidence.ServiceGrant.ServiceClientId == request.ResourceId && evidence.ServiceGrant.SurfaceOrigin == request.Origin &&
                AuditMetadata.IsSafeStableIdentifier(evidence.ServiceGrant.GrantId) && !evidence.ServiceGrant.GrantId.Contains('@', StringComparison.Ordinal))))
        {
            grants.InvalidateRevocation(request.TenantId, request.ResourceId, Hexalith.ChatBot.Contracts.Enums.ChatBotSurfaceOrigins.ToWireValue(request.Origin), evidence!.ServiceGrant?.GrantId ?? string.Empty);
        }

        if (evidence is null)
        {
            ChatBotAuthorityLog.EvidenceRejected(logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<ChatBotRequestAuthorizer>.Instance, request.Owner, request.Operation, "absent");
            return null;
        }

        return ValidateEvidence(evidence, request, started, clock.UtcNow) ? evidence : null;
    }

    private bool ValidateEvidence(ChatBotOwnerAuthorityEvidence evidence, ChatBotOwnerAuthorityRequest request, DateTimeOffset started, DateTimeOffset now)
    {
        string? reason = EvidenceRejectionReason(evidence, request, started, now);
        if (reason is null) { return true; }
        ChatBotAuthorityLog.EvidenceRejected(logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<ChatBotRequestAuthorizer>.Instance, request.Owner, request.Operation, reason);
        return false;
    }

    private static bool HasValidGrantMetadata(ServiceClientGrant grant)
        => AuditMetadata.IsSafeStableIdentifier(grant.GrantId) && !grant.GrantId.Contains('@', StringComparison.Ordinal) &&
            AuditMetadata.IsSafeStableIdentifier(grant.CommandSetVersion) && !grant.CommandSetVersion.Contains('@', StringComparison.Ordinal) &&
            Enum.IsDefined(grant.ClientClass) && grant.ExpiresAt.Offset == TimeSpan.Zero &&
            grant.Scopes is not null && grant.Scopes.Count > 0 && grant.AllowedCommandNames is not null && grant.AllowedQueryNames is not null &&
            (grant.DelegatedUserId is null || (AuditMetadata.IsSafeStableIdentifier(grant.DelegatedUserId) && !grant.DelegatedUserId.Contains('@', StringComparison.Ordinal))) &&
            (grant.OAuthGrantEvidenceFingerprint is null || (AuditMetadata.IsSafeStableIdentifier(grant.OAuthGrantEvidenceFingerprint) && !grant.OAuthGrantEvidenceFingerprint.Contains('@', StringComparison.Ordinal))) &&
            (grant.MailboxPatternRef is null || IsSafeGovernancePrincipal(grant.MailboxPatternRef)) &&
            (grant.GrantedPermissions is null || grant.GrantedPermissions.All(IsSafeGovernancePrincipal)) &&
            (grant.RotationGeneration is null or >= 1) &&
            (grant.PredecessorGrantId is null || IsSafeGovernancePrincipal(grant.PredecessorGrantId)) &&
            (grant.KeyFingerprint is null || IsSafeGovernancePrincipal(grant.KeyFingerprint)) &&
            (grant.InitiatorActorId is null || IsSafeGovernancePrincipal(grant.InitiatorActorId)) &&
            (grant.ApproverActorId is null || IsSafeGovernancePrincipal(grant.ApproverActorId)) &&
            (grant.PolicySnapshotId is null || IsSafeGovernancePrincipal(grant.PolicySnapshotId));

    private bool HasValidGrantScopes(ServiceClientGrant grant)
        => grant.Scopes.All(static scope => AuditMetadata.IsSafeStableIdentifier(scope) && scope != "*" && !scope.Contains('@', StringComparison.Ordinal)) &&
            grant.AllowedCommandNames.All(name => AuditMetadata.IsSafeStableIdentifier(name) && name != "*" && catalog.Find(name, false) is { RequiresHuman: false }) &&
            grant.AllowedQueryNames.All(name => AuditMetadata.IsSafeStableIdentifier(name) && name != "*" && catalog.Find(name, true) is { RequiresHuman: false });

    /// <summary>Checks the original request binding, observation, revocation freshness, and expiry bounds.</summary>
    internal static bool IsValidEvidence(ChatBotOwnerAuthorityEvidence evidence, ChatBotOwnerAuthorityRequest request, DateTimeOffset started, DateTimeOffset now)
        => EvidenceRejectionReason(evidence, request, started, now) is null;

    private static string? EvidenceRejectionReason(ChatBotOwnerAuthorityEvidence evidence, ChatBotOwnerAuthorityRequest request, DateTimeOffset started, DateTimeOffset now)
    {
        if (evidence.Request != request) { return "request-mismatch"; }
        if (!evidence.IsAllowed) { return "not-allowed"; }
        if (evidence.IsRevoked) { return "revoked"; }
        if (!AuditMetadata.IsSafeStableIdentifier(evidence.EvidenceId) || evidence.EvidenceId.Contains('@', StringComparison.Ordinal)) { return "invalid-evidence-reference"; }
        if (!AuditMetadata.IsSafeStableIdentifier(evidence.Version) || evidence.Version.Contains('@', StringComparison.Ordinal)) { return "invalid-version-reference"; }
        if (evidence.ObservedAt.Offset != TimeSpan.Zero || evidence.RevocationCheckedAt.Offset != TimeSpan.Zero || evidence.ExpiresAt.Offset != TimeSpan.Zero) { return "non-utc-timestamp"; }
        if (evidence.ObservedAt > now || evidence.RevocationCheckedAt > now) { return "future-observation"; }
        if (evidence.RevocationCheckedAt < evidence.ObservedAt) { return "invalid-revocation-order"; }
        if (now - evidence.ObservedAt >= ServiceClientGrantProjectionCache.NormalGrantStaleness) { return "observation-expired"; }
        if (now - evidence.RevocationCheckedAt >= ServiceClientGrantProjectionCache.RevocationStaleness) { return "revocation-expired"; }
        if (evidence.ExpiresAt <= now) { return "evidence-expired"; }
        if (request.RequireCurrent && (evidence.ObservedAt < started || evidence.RevocationCheckedAt < started)) { return "not-current"; }
        return null;
    }

    private static ChatBotOwnerAuthorityRequest Request(ChatBotRequestContext context, string owner, string resource, string operation, string authority, bool current)
        => new(owner, context.SubjectId, context.TenantId!, resource, operation, authority, context.ActorClass, context.Origin, current);

    private static bool RequiresCallerProjectScope(ChatBotAuthorityRequirement row, string operation)
        => row.RequiresProject && operation != nameof(ScoreMailboxMessageAssociation);

    private static ChatBotOwnerAuthorityRequest RequestForPrincipal(ChatBotRequestContext context, string principalId, string owner, string resource, string operation, string authority, bool current)
        => new(owner, principalId, context.TenantId!, resource, operation, authority, context.ActorClass, context.Origin, current);

    private static bool IsSafeGovernancePrincipal(string? value)
        => AuditMetadata.IsSafeStableIdentifier(value) &&
            !value!.Contains('@', StringComparison.Ordinal) &&
            !string.Equals(value, "*", StringComparison.Ordinal);

    private static bool TryResolveTwoOwnerSecondPrincipal(
        ChatBotRequestContext context,
        string? initiatorId,
        string? approverId,
        out string? secondOwner)
    {
        secondOwner = null;
        if (context.IsMachine ||
            !string.Equals(context.ActorClass, "human", StringComparison.Ordinal) ||
            !IsSafeGovernancePrincipal(initiatorId) ||
            !IsSafeGovernancePrincipal(approverId) ||
            string.Equals(initiatorId, approverId, StringComparison.Ordinal))
        {
            return false;
        }

        if (string.Equals(context.SubjectId, initiatorId, StringComparison.Ordinal))
        {
            secondOwner = approverId;
            return true;
        }

        if (string.Equals(context.SubjectId, approverId, StringComparison.Ordinal))
        {
            secondOwner = initiatorId;
            return true;
        }

        return false;
    }

    private static bool TryReadOptionalPropertyPresence(JsonElement element, string name, out bool isPresentAndNonNull)
    {
        isPresentAndNonNull = false;
        JsonProperty[] matches = element.EnumerateObject()
            .Where(property => string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (matches.Length > 1)
        {
            return false;
        }

        isPresentAndNonNull = matches.Length == 1 && matches[0].Value.ValueKind != JsonValueKind.Null;
        return true;
    }

    private static bool TryReadOptionalInt64(JsonElement element, string name, out long? value)
    {
        value = null;
        JsonProperty[] matches = element.EnumerateObject()
            .Where(property => string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (matches.Length == 0 || (matches.Length == 1 && matches[0].Value.ValueKind == JsonValueKind.Null))
        {
            return false;
        }

        if (matches.Length == 1 && matches[0].Value.ValueKind == JsonValueKind.Number && matches[0].Value.TryGetInt64(out long parsed))
        {
            value = parsed;
            return true;
        }

        value = -1;
        return true;
    }

    private static ChatBotAuthorityDecision Denied(string operation) => new(null, operation switch
    {
        nameof(Hexalith.ChatBot.Contracts.Commands.AssignTenantAdminRole) or nameof(Hexalith.ChatBot.Contracts.Commands.SetAssociationConfidenceThresholds)
            or nameof(Hexalith.ChatBot.Contracts.Commands.SubmitTenantPolicyChange) or nameof(Hexalith.ChatBot.Contracts.Commands.ApproveTenantPolicyChange) => ChatBotAuthorizationReasonCodes.ThresholdPolicyUnauthorized,
        nameof(Hexalith.ChatBot.Contracts.Commands.SubmitEscalationPolicyChange) => ChatBotAuthorizationReasonCodes.EscalationPolicyUnauthorized,
        nameof(Hexalith.ChatBot.Contracts.Commands.SubmitNotificationRoutingChange) => ChatBotAuthorizationReasonCodes.NotificationRoutingUnauthorized,
        _ => ChatBotAuthorizationReasonCodes.AuthorizationDenied,
    }, []);

    private static string? ReadString(JsonElement element, string name)
    {
        JsonProperty[] matches = element.EnumerateObject().Where(property => string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)).ToArray();
        return matches.Length == 1 && matches[0].Value.ValueKind == JsonValueKind.String ? matches[0].Value.GetString() : null;
    }

    private static void CollectReferences(JsonElement element, string[] names, List<string> values, bool allowNullApproverRef = false,
        string? ignoredRootProperty = null)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                CollectReferences(item, names, values, allowNullApproverRef);
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, ignoredRootProperty, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (names.Contains(property.Name, StringComparer.OrdinalIgnoreCase))
                {
                    if (property.Value.ValueKind == JsonValueKind.Null &&
                        (new[] { "ResolvedPartyRef", "AssigneeRef", "ReviewerRef", "PreviousAssigneeRef" }.Contains(property.Name, StringComparer.OrdinalIgnoreCase) ||
                         (allowNullApproverRef && string.Equals(property.Name, "ApproverRef", StringComparison.OrdinalIgnoreCase))))
                    {
                        continue;
                    }

                    if (property.Value.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement reference in property.Value.EnumerateArray())
                        {
                            values.Add(reference.ValueKind == JsonValueKind.String ? reference.GetString()! : string.Empty);
                        }
                    }
                    else
                    {
                        values.Add(property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString()! : string.Empty);
                    }
                }

                CollectReferences(property.Value, names, values, allowNullApproverRef);
            }
        }
    }

    private static bool ValidTenantTargets(JsonElement element, string tenant)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            return element.EnumerateArray().All(item => ValidTenantTargets(item, tenant));
        }

        return element.ValueKind != JsonValueKind.Object || element.EnumerateObject().All(property =>
            (!(property.Name.EndsWith("TenantId", StringComparison.OrdinalIgnoreCase) || property.Name.EndsWith("TenantRef", StringComparison.OrdinalIgnoreCase)) ||
                (property.Value.ValueKind == JsonValueKind.String && property.Value.GetString() == tenant)) && ValidTenantTargets(property.Value, tenant));
    }
}
