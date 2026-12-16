using System.Text.Json;
using System.Text.Json.Serialization;

namespace TripBooking.Shared;

public static class JsonDefaults
{
    /// <summary>Cùng cấu hình JSON với API (camelCase, enum dạng chuỗi) cho HttpClient.</summary>
    public static readonly JsonSerializerOptions Web = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
