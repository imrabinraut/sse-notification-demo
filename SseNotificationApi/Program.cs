using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCors(options =>
{
    options.AddPolicy("NextJsCors", policy =>
    {
        policy
            .WithOrigins("http://localhost:3000")
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

builder.Services.AddSingleton<NotificationHub>();
builder.Services.AddSingleton<NotificationStore>();

var app = builder.Build();

app.UseCors("NextJsCors");

app.MapGet("/", () => "SSE Notification API is running...");

app.MapGet("/api/health", () => Results.Ok(new
{
    code = "200",
    message = "SSE Notification API is healthy"
}));

app.MapGet("/api/notification/{userId}", (
    string userId,
    NotificationStore store) =>
{
    var notifications = store.GetByUser(userId);

    return Results.Ok(new
    {
        code = "200",
        message = "Notifications retrieved successfully",
        data = notifications,
        errors = Array.Empty<string>()
    });
});

app.MapGet("/api/notifications/{userId}/unread", (
    string userId,
    NotificationStore store) =>
{
    var notifications = store.GetUnreadByUser(userId);

    return Results.Ok(new
    {
        code = "200",
        message = "Unread notifications retrieved successfully",
        data = notifications,
        errors = Array.Empty<string>()
    });
});

app.MapPost("/api/notifications/send", async (
    SendNotificationRequest request,
    NotificationStore store,
    NotificationHub hub) =>
{
    if (string.IsNullOrEmpty(request.userId))
    {
        return Results.BadRequest(new
        {
            code = "400",
            message = "Failed",
            data = (object?)null,
            errors = new[] { "User ID cannot be null or empty" }
        });
    }

    var notification = new NotificationDto
    {
        notificationId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        userId = request.userId,
        title = request.title,
        message = request.message,
        type = request.type ?? "info",
        isRead = false,
        createdUtcDate = DateTime.UtcNow
    };

    store.Add(notification);

    await hub.SendToUserAsync(request.userId, notification);

    return Results.Ok(new
    {
        code = "200",
        message = "Notification sent successfully",
        data = notification,
        errors = Array.Empty<string>()
    });
});

app.MapPost("/api/notifications/{notificationId:long}/read", (
    long notificationId,
    NotificationStore store) =>
{
    var updated = store.MarkAsRead(notificationId);

    if (!updated)
    {
        return Results.NotFound(new
        {
            code = "404",
            message = "Notification not found.",
            data = (object?)null,
            errors = Array.Empty<string>()
        });
    }

    return Results.Ok(new
    {
        code = "200",
        message = "Notification marked as read successfully.",
        data = (object?)null,
        errors = Array.Empty<string>()
    });
});

app.MapGet("/api/notifications/stream/{userId}", async (
    string userId,
    HttpContext httpContext,
    NotificationHub hub,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrEmpty(userId))
    {
        httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    httpContext.Response.ContentType = "text/event-stream";
    httpContext.Response.Headers.Append("Cache-Control", "no-cache");
    httpContext.Response.Headers.Append("Connection", "Keep-Alive");
    httpContext.Response.Headers.Append("X-Accel-Buffering", "no");

    var subscription = hub.Subscribe(userId);

    try
    {
        await httpContext.Response.WriteAsync($": Connected to notification stream for user {userId}\n\n", cancellationToken);
        await httpContext.Response.Body.FlushAsync(cancellationToken);

        await foreach (var notification in subscription.reader.ReadAllAsync(cancellationToken))
        {
            var json = System.Text.Json.JsonSerializer.Serialize(notification,
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });

            await httpContext.Response.WriteAsync($"id: {notification.notificationId}\n", cancellationToken);
            await httpContext.Response.WriteAsync("event: notification\n", cancellationToken);
            await httpContext.Response.WriteAsync($"data: {json}\n\n", cancellationToken);

            await httpContext.Response.Body.FlushAsync(cancellationToken);
        }
    }
    catch (OperationCanceledException)
    {
        //Browser disconnected.   
    }
    finally
    {
        hub.Unsubscribe(userId, subscription.connectionId);
    }
});

app.Run();

public sealed class SendNotificationRequest
{
    public string userId { get; set; } = string.Empty;
    public string title { get; set; } = "New Notification";
    public string message { get; set; } = string.Empty;
    public string? type { get; set; }
}

public sealed class NotificationDto
{
    public long notificationId { get; set; }
    public string userId { get; set; } = string.Empty;
    public string title { get; set; } = string.Empty;
    public string message { get; set; } = string.Empty;
    public string type { get; set; } = "info";
    public bool isRead { get; set; }
    public DateTime createdUtcDate { get; set; }
}

public sealed class NotificationStore
{
    private readonly ConcurrentDictionary<long, NotificationDto> _notifications = new();

    public void Add(NotificationDto notification)
    {
        _notifications.TryAdd(notification.notificationId, notification);
    }

    public IReadOnlyList<NotificationDto> GetByUser(string userId)
    {
        return _notifications.Values
            .Where(x => x.userId == userId)
            .ToList();
    }

    public IReadOnlyList<NotificationDto> GetUnreadByUser(string userId)
    {
        return _notifications.Values
            .Where(x => x.userId == userId && !x.isRead)
            .OrderByDescending(x => x.createdUtcDate)
            .ToList();
    }

    public bool MarkAsRead(long notificationId)
    {
        if (!_notifications.TryGetValue(notificationId, out var notification))
            return false;

        notification.isRead = true;
        return true;
    }
}

public sealed class NotificationHub
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, Channel<NotificationDto>>> _clients = new();

    public (Guid connectionId, ChannelReader<NotificationDto> reader) Subscribe(string userId)
    {
        var connectionId = Guid.NewGuid();

        var channel = Channel.CreateUnbounded<NotificationDto>(
            new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false
            }
        );

        var userConnections = _clients.GetOrAdd(
            userId,
            _ => new ConcurrentDictionary<Guid, Channel<NotificationDto>>()
        );

        userConnections.TryAdd(connectionId, channel);

        return (connectionId, channel.Reader);
    }

    public void Unsubscribe(string userId, Guid connectionId)
    {
        if (!_clients.TryGetValue(userId, out var userConnections))
            return;

        if (userConnections.TryRemove(connectionId, out var channel))
        {
            channel.Writer.TryComplete();
        }

        if (userConnections.IsEmpty)
        {
            _clients.TryRemove(userId, out _);
        }
    }

    public async Task SendToUserAsync(string userId, NotificationDto notification)
    {
        if (!_clients.TryGetValue(userId, out var userConnections))
            return;

        foreach (var connection in userConnections)
        {
            await connection.Value.Writer.WriteAsync(notification);
        }
    }
}