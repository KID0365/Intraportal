using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Intraportal;

public sealed record PortalSettings(string TrustedProxies, string HttpPorts, string BaseURL, LogLevel Level)
{
    public static PortalSettings Load(string directory)
    {
        var file = Path.Combine(directory, "settings.json");
        var defaults = new JsonObject {
            ["PORTAL_TRUSTED_PROXIES"] = "",
            ["ASPNETCORE_HTTP_PORTS"] = "8080",
            ["baseURL"] = "",
            ["logLevel"] = "close"
        };
        var first = !File.Exists(file);
        JsonObject data;
        if (first)
        {
            // Import the previous deployment's environment only on first creation.
            foreach (var key in new[] { "PORTAL_TRUSTED_PROXIES", "ASPNETCORE_HTTP_PORTS" })
                if (Environment.GetEnvironmentVariable(key)?.Trim() is { Length: > 0 } value)
                    defaults[key] = value;
            data = defaults;
        }
        else
        {
            try
            {
                data = JsonNode.Parse(File.ReadAllText(file), new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                    new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject
                    ?? throw new JsonException();
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"settings.json 格式有误，请检查第 {1 + (ex.LineNumber ?? 0)} 行附近的 JSON。");
            }
        }

        string Read(string key)
        {
            if (!data.TryGetPropertyValue(key, out var node)) return defaults[key]!.ToString();
            if (node?.GetValueKind() == JsonValueKind.String ||
                (key == "ASPNETCORE_HTTP_PORTS" && node?.GetValueKind() == JsonValueKind.Number))
                return node.ToString().Trim();
            throw new InvalidDataException($"settings.json 中 {key} 的值格式有误。");
        }

        var proxies = Read("PORTAL_TRUSTED_PROXIES");
        foreach (var entry in proxies.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            if (!IPAddress.TryParse(entry, out _) && !System.Net.IPNetwork.TryParse(entry, out _))
                throw new InvalidDataException("settings.json 的 PORTAL_TRUSTED_PROXIES 需要逗号分隔的 IP 或 CIDR 网段。");

        var ports = Read("ASPNETCORE_HTTP_PORTS").Split(';', StringSplitOptions.TrimEntries);
        if (ports.Any(p => !ushort.TryParse(p, System.Globalization.NumberStyles.None, null, out var n) || n == 0))
            throw new InvalidDataException("settings.json 的 ASPNETCORE_HTTP_PORTS 需要 1 至 65535 的端口号，多项用分号分隔。");

        var path = Read("baseURL");
        if (path.EndsWith('/')) path = path[..^1];
        if (path.Length > 256 || !Regex.IsMatch(path, @"\A(?:/[a-zA-Z0-9._~-]+)*\z") ||
            path.Split('/').Any(p => p is "." or "..") || new PathString(path).StartsWithSegments("/_intra"))
            throw new InvalidDataException("settings.json 的 baseURL 需要为空或 /portal 这样的路径，不能包含空段、相对路径、保留路径 /_intra 或特殊字符。");

        var level = Read("logLevel");
        if (level.Equals("close", StringComparison.OrdinalIgnoreCase)) level = "None";
        if (!Enum.GetNames<LogLevel>().Contains(level, StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("settings.json 的 logLevel 可选 close、Error、Warning、Information、Debug、Trace、Critical。");

        if (first)
        {
            var pending = file + ".new";
            File.WriteAllText(pending, defaults.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine);
            File.Move(pending, file);
        }
        return new(proxies, string.Join(';', ports), path, Enum.Parse<LogLevel>(level, true));
    }
}
