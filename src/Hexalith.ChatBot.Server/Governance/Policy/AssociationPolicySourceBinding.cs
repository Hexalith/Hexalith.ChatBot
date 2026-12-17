namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>An exact source selector binding backed by a verified capture digest.</summary>
/// <param name="MailboxId">The exact mailbox in the verified capture.</param>
/// <param name="SourceContext">The source context in the verified capture.</param>
/// <param name="CaptureDigest">The verified digest of the capture.</param>
internal sealed record AssociationPolicySourceBinding(string MailboxId, string SourceContext, string CaptureDigest);
