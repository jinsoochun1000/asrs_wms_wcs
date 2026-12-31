using System.Text.Json;
using System.Text.Json.Serialization;
using AsrsDemo.Domain.Interfacing;
using AsrsDemo.Infrastructure.Persistence;

namespace AsrsDemo.Infrastructure.Interfacing;

/// <summary>인터페이스 메시지를 기록하고 읽는다. 저장은 하지 않으므로 업무 데이터와 함께 한 트랜잭션으로 저장된다.</summary>
public static class InterfaceWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public static void SendToWcs<TPayload>(
        this AsrsDbContext db, InterfaceMessageType type, string taskNo, TPayload payload, DateTime now) =>
        db.Add(new WmsToWcsMessage(Guid.NewGuid(), type, taskNo, JsonSerializer.Serialize(payload, JsonOptions), now));

    public static void SendToWms<TPayload>(
        this AsrsDbContext db, InterfaceMessageType type, string taskNo, TPayload payload, DateTime now) =>
        db.Add(new WcsToWmsMessage(Guid.NewGuid(), type, taskNo, JsonSerializer.Serialize(payload, JsonOptions), now));

    public static TPayload ReadPayload<TPayload>(this InterfaceMessage message) =>
        JsonSerializer.Deserialize<TPayload>(message.Payload, JsonOptions)
        ?? throw new InvalidOperationException($"메시지 {message.MessageId}의 본문이 비어 있습니다.");
}
