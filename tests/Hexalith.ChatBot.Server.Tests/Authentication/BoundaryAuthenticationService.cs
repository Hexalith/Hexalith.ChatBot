using System.Security.Claims;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;

namespace Hexalith.ChatBot.Server.Tests.Authentication;

/// <summary>Records the framework challenge or forbid a passthrough authorization result performs.</summary>
internal sealed class BoundaryAuthenticationService : IAuthenticationService
{
    /// <summary>Gets the number of framework challenges.</summary>
    public int Challenges { get; private set; }

    /// <summary>Gets the number of framework forbids.</summary>
    public int Forbids { get; private set; }

    /// <inheritdoc />
    public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) => Task.FromResult(AuthenticateResult.NoResult());

    /// <inheritdoc />
    public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
    {
        Challenges++;
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
    {
        Forbids++;
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties)
        => throw new NotSupportedException("A boundary denial never signs in.");

    /// <inheritdoc />
    public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
        => throw new NotSupportedException("A boundary denial never signs out.");
}
