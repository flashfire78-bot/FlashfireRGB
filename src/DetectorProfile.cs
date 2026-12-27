using System.Text.Json;

namespace FlashfireRGB;

internal static class DetectorProfile
{
    private const int MaxBytes=1024*1024;
    private static Dictionary<string,bool> Read(string json)
    {
        if(System.Text.Encoding.UTF8.GetByteCount(json)>MaxBytes)throw new InvalidDataException("Detector profile too large.");
        using var doc=JsonDocument.Parse(json);
        var values=doc.RootElement.GetProperty("Detectors").GetProperty("detectors");
        var result=new Dictionary<string,bool>(StringComparer.Ordinal);
        foreach(var x in values.EnumerateObject())
        {
            if(x.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)||!result.TryAdd(x.Name,x.Value.GetBoolean()))
                throw new InvalidDataException("Detector choices must be unique Boolean values.");
        }
        return result;
    }
    internal static string Build(string packaged,string? portable)
    {
        var data=Read(packaged);
        if(portable is not null)
        {
            var choices=Read(portable);
            // Only the explicitly tested, packaged enabled detector set may run as LocalSystem.
            // Explicit portable opt-outs are respected; unknown/disabled choices cannot broaden it.
            foreach(var key in data.Keys.ToArray())
                if(data[key]&&choices.TryGetValue(key,out var enabled))data[key]=enabled;
        }
        return JsonSerializer.Serialize(new { Detectors=new { detectors=data } },new JsonSerializerOptions { WriteIndented=true });
    }
}
