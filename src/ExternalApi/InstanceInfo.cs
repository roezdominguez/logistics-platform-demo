namespace LogiFlow.ExternalApi;

/// <summary>Identidad de esta réplica. En Docker, el hostname es el id corto del contenedor.</summary>
public sealed record InstanceInfo(string Name)
{
    public static InstanceInfo FromEnvironment() =>
        new(Environment.GetEnvironmentVariable("INSTANCE_NAME") is { Length: > 0 } name ? name : Environment.MachineName);
}
