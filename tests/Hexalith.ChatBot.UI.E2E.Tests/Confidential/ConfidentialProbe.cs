using Hexalith.ChatBot.UI.Hosting.Confidential;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.FluentUI.AspNetCore.Components;

namespace Hexalith.ChatBot.UI.E2E.Tests.Confidential;

/// <summary>Inert, server-only qualification component with its own fixture authority.</summary>
public sealed class ConfidentialProbe : ComponentBase
{
    /// <summary>Gets or sets the context supplied by the actual ChatBot outlet.</summary>
    [CascadingParameter] public ConfidentialProjectSession Session { get; set; } = null!;

    /// <summary>Gets or sets the separate probe credential issuer.</summary>
    [Inject] public ConfidentialProbeAuthority Authority { get; set; } = null!;

    private bool _mounted;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        string credential = Authority.Issue(Session);
        _mounted = !Authority.Consume(credential, ConfidentialProbeAuthority.Audience, Session with { InteractiveSession = "different-session" })
            && !Authority.Consume(credential, "different-audience", Session)
            && Authority.Consume(credential, ConfidentialProbeAuthority.Audience, Session)
            && !Authority.Consume(credential, ConfidentialProbeAuthority.Audience, Session);
    }

    /// <inheritdoc />
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (_mounted)
        {
            builder.OpenComponent<FluentText>(0);
            builder.AddAttribute(1, nameof(FluentText.ChildContent), (RenderFragment)(content => content.AddContent(0, "Confidential host probe mounted")));
            builder.CloseComponent();
        }
    }
}
