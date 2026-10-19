namespace RelayGrid.Messaging;

public sealed class RabbitMqOptions
{
    public const string Section = "RabbitMq";

    public string Host { get; set; } = "localhost";

    public int Port { get; set; } = 5672;

    public string Username { get; set; } = "guest";

    /// <summary>When empty, the <c>RABBITMQ_PASSWORD</c> variable (from .env) is used.</summary>
    public string Password { get; set; } = string.Empty;

    public string VirtualHost { get; set; } = "/";

    /// <summary>Shown in the RabbitMQ management UI so connections are easy to identify.</summary>
    public string ClientName { get; set; } = "relaygrid";

    /// <summary>Messages a consumer may hold unacknowledged at once (backpressure).</summary>
    public ushort Prefetch { get; set; } = 16;

    public TimeSpan PublishTimeout { get; set; } = TimeSpan.FromSeconds(10);
}
