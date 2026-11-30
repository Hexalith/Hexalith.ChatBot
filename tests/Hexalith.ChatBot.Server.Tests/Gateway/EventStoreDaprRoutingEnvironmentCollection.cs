namespace Hexalith.ChatBot.Server.Tests.Gateway;

/// <summary>Isolates tests that temporarily set the process-wide Dapr routing environment.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EventStoreDaprRoutingEnvironmentCollection
{
    /// <summary>The xUnit collection name.</summary>
    public const string Name = "eventstore-dapr-routing-environment";
}
