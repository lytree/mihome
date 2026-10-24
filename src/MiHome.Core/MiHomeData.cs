using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MiHome;

/// <summary>
/// 访问随程序集嵌入的领域数据表（<c>Data/*.json</c>）。
/// 需要更新时用 <c>tools/MiHomeDataGen.cs</c> 重新生成。
/// </summary>
public static class MiHomeData
{
    private const string Prefix = "MiHome.Data.";

    private static readonly Lazy<JsonDocument> Miio2Miot = new(() => Load("miio2miot_specs.json"));
    private static readonly Lazy<JsonDocument> DeviceCustomizes = new(() => Load("device_customizes.json"));
    private static readonly Lazy<JsonDocument> Translations = new(() => Load("translation_languages.json"));

    /// <summary><c>MIIO_TO_MIOT_SPECS</c>：老 miIO 型号 → miot-spec 适配规则。</summary>
    public static JsonElement Miio2MiotSpecs => Miio2Miot.Value.RootElement;

    /// <summary><c>DEVICE_CUSTOMIZES</c>：按型号的实体/属性定制。</summary>
    public static JsonElement DeviceCustomizesRoot => DeviceCustomizes.Value.RootElement;

    /// <summary><c>TRANSLATION_LANGUAGES</c>：属性/枚举的多语言名称。</summary>
    public static JsonElement TranslationLanguages => Translations.Value.RootElement;

    /// <summary>打开任意嵌入的数据文件。</summary>
    public static Stream Open(string fileName)
    {
        var assembly = typeof(MiHomeData).Assembly;
        var name = Prefix + fileName;
        var stream = assembly.GetManifestResourceStream(name)
            ?? assembly.GetManifestResourceStream(
                assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(fileName, StringComparison.Ordinal))
                ?? string.Empty);
        if (stream is null)
        {
            throw new MiHomeException($"缺少嵌入资源 {name}（可用资源：{string.Join(", ", assembly.GetManifestResourceNames())}）");
        }

        return stream;
    }

    public static JsonDocument Load(string fileName)
    {
        using var stream = Open(fileName);
        return JsonDocument.Parse(stream);
    }

    public static JsonElement LoadElement(string fileName)
    {
        using var document = Load(fileName);
        return document.RootElement.Clone();
    }

    public static JsonNode? LoadNode(string fileName)
    {
        using var stream = Open(fileName);
        return JsonNode.Parse(stream);
    }
}
