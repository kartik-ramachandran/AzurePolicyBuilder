using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

// Policy expressions compile against these types with `using ApimPolicyStudio.Core.Gateway.Runtime;`,
// so the public names mirror the APIM expression surface exactly (IResponse, Jwt, IMessageBody ...).
// Real policy XML casts to them by name, e.g. ((IResponse)context.Variables["x"]).StatusCode.
namespace ApimPolicyStudio.Core.Gateway.Runtime;

/// <summary>Headers / query: APIM exposes GetValueOrDefault as instance members (comma-joins multi-values).</summary>
public interface IHeaders : IReadOnlyDictionary<string, string[]>
{
    string GetValueOrDefault(string name);
    string GetValueOrDefault(string name, string defaultValue);
}

/// <summary>context.Variables — instance members so policy code never hits BCL extension ambiguity.</summary>
public interface IVariables : IReadOnlyDictionary<string, object>
{
    object GetValueOrDefault(string name);
    object GetValueOrDefault(string name, object defaultValue);
    T GetValueOrDefault<T>(string name);
    T GetValueOrDefault<T>(string name, T defaultValue);
}

public interface IContext
{
    IApi Api { get; }
    IDeployment Deployment { get; }
    TimeSpan Elapsed { get; }
    ILastError LastError { get; }
    IOperation Operation { get; }
    IProduct Product { get; }
    IRequest Request { get; }
    Guid RequestId { get; }
    IResponse Response { get; }
    ISubscription Subscription { get; }
    DateTime Timestamp { get; }
    bool Tracing { get; }
    IUser User { get; }
    IVariables Variables { get; }
    void Trace(string message);
}

public interface IApi
{
    string Id { get; }
    string Name { get; }
    string Path { get; }
    IEnumerable<string> Protocols { get; }
    Uri ServiceUrl { get; }
    ISubscriptionKeyParameterNames SubscriptionKeyParameterNames { get; }
    string Version { get; }
    string Revision { get; }
    bool IsCurrentRevision { get; }
}

public interface ISubscriptionKeyParameterNames
{
    string Header { get; }
    string Query { get; }
}

public interface IDeployment
{
    string GatewayId { get; }
    string Region { get; }
    string ServiceId { get; }
    string ServiceName { get; }
    IReadOnlyDictionary<string, X509Certificate2> Certificates { get; }
}

public interface ILastError
{
    string Source { get; }
    string Reason { get; }
    string Message { get; }
    string Scope { get; }
    string Section { get; }
    string Path { get; }
    string PolicyId { get; }
}

public interface IOperation
{
    string Id { get; }
    string Method { get; }
    string Name { get; }
    string UrlTemplate { get; }
}

public interface IGroup
{
    string Id { get; }
    string Name { get; }
}

public interface IProduct
{
    IEnumerable<IApi> Apis { get; }
    bool ApprovalRequired { get; }
    IEnumerable<IGroup> Groups { get; }
    string Id { get; }
    string Name { get; }
    string State { get; }
    int? SubscriptionLimit { get; }
    bool SubscriptionRequired { get; }
}

public interface ISubscription
{
    DateTime CreatedDate { get; }
    DateTime? EndDate { get; }
    string Id { get; }
    string Key { get; }
    string Name { get; }
    string PrimaryKey { get; }
    string SecondaryKey { get; }
    DateTime? StartDate { get; }
}

public interface IUserIdentity
{
    string Id { get; }
    string Provider { get; }
}

public interface IUser
{
    string Email { get; }
    string FirstName { get; }
    IEnumerable<IGroup> Groups { get; }
    string Id { get; }
    IEnumerable<IUserIdentity> Identities { get; }
    string LastName { get; }
    string Note { get; }
    DateTime RegistrationDate { get; }
}

public interface IUrl
{
    string Host { get; }
    string Path { get; }
    int Port { get; }
    IHeaders Query { get; }
    string QueryString { get; }
    string Scheme { get; }
}

public interface IMessageBody
{
    T As<T>(bool preserveContent = false);
    IDictionary<string, IList<string>> AsFormUrlEncodedContent(bool preserveContent = false);
}

public interface IRequest
{
    IMessageBody Body { get; }
    X509Certificate2 Certificate { get; }
    IHeaders Headers { get; }
    string IpAddress { get; }
    IReadOnlyDictionary<string, string> MatchedParameters { get; }
    string Method { get; }
    IUrl OriginalUrl { get; }
    IUrl Url { get; }
}

public interface IResponse
{
    IMessageBody Body { get; }
    IHeaders Headers { get; }
    int StatusCode { get; }
    string StatusReason { get; }
}

public class Jwt
{
    public string Algorithm { get; init; } = string.Empty;
    public IEnumerable<string> Audiences { get; init; } = Array.Empty<string>();
    public IHeaders Claims { get; init; } = new HeaderBag();
    public DateTime? ExpirationTime { get; init; }
    public string Id { get; init; } = string.Empty;
    public string Issuer { get; init; } = string.Empty;
    public DateTime? IssuedAt { get; init; }
    public DateTime? NotBefore { get; init; }
    public string Subject { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;

    internal string Raw { get; init; } = string.Empty;
}

public class BasicAuthCredentials
{
    public string Password { get; init; } = string.Empty;
    public string UserId { get; init; } = string.Empty;
}

/// <summary>Extension methods APIM exposes to policy expressions.</summary>
public static class ApimExpressionExtensions
{
    public static Jwt AsJwt(this string value) => TryParseJwt(value, out var jwt) ? jwt : null!;

    public static bool TryParseJwt(this string value, out Jwt result)
    {
        result = null!;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var token = value.Trim();
        if (token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) token = token[7..].Trim();
        try
        {
            var handler = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler();
            if (!handler.CanReadToken(token)) return false;
            result = JwtFactory.FromToken(handler.ReadJwtToken(token), token);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static BasicAuthCredentials AsBasic(this string value) => TryParseBasic(value, out var c) ? c : null!;

    public static bool TryParseBasic(this string value, out BasicAuthCredentials result)
    {
        result = null!;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var raw = value.Trim();
        if (raw.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase)) raw = raw[6..].Trim();
        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(raw));
            var idx = decoded.IndexOf(':');
            if (idx < 0) return false;
            result = new BasicAuthCredentials { UserId = decoded[..idx], Password = decoded[(idx + 1)..] };
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static byte[] Encrypt(this byte[] input, string alg, byte[] key, byte[] iv) => Crypto(input, alg, key, iv, encrypt: true);
    public static byte[] Decrypt(this byte[] input, string alg, byte[] key, byte[] iv) => Crypto(input, alg, key, iv, encrypt: false);

    private static byte[] Crypto(byte[] input, string alg, byte[] key, byte[] iv, bool encrypt)
    {
        using System.Security.Cryptography.SymmetricAlgorithm a = alg.ToLowerInvariant() switch
        {
            "aes" => System.Security.Cryptography.Aes.Create(),
            "tripledes" or "3des" => System.Security.Cryptography.TripleDES.Create(),
            _ => throw new NotSupportedException($"Algorithm '{alg}' is not supported.")
        };
        a.Key = key;
        a.IV = iv;
        using var t = encrypt ? a.CreateEncryptor() : a.CreateDecryptor();
        return t.TransformFinalBlock(input, 0, input.Length);
    }
}

internal static class JwtFactory
{
    public static Jwt FromToken(System.IdentityModel.Tokens.Jwt.JwtSecurityToken token, string raw)
    {
        var claims = token.Claims
            .GroupBy(c => c.Type)
            .Aggregate(new HeaderBag(), (bag, g) => { bag[g.Key] = g.Select(c => c.Value).ToArray(); return bag; });
        DateTime? Epoch(string name) => claims.TryGetValue(name, out var v) && long.TryParse(v.FirstOrDefault(), out var s)
            ? DateTimeOffset.FromUnixTimeSeconds(s).UtcDateTime
            : null;
        return new Jwt
        {
            Algorithm = token.Header.Alg ?? string.Empty,
            Audiences = token.Audiences.ToArray(),
            Claims = claims,
            ExpirationTime = Epoch("exp"),
            Id = token.Id ?? string.Empty,
            Issuer = token.Issuer ?? string.Empty,
            IssuedAt = Epoch("iat"),
            NotBefore = Epoch("nbf"),
            Subject = token.Subject ?? string.Empty,
            Type = token.Header.Typ ?? string.Empty,
            Raw = raw
        };
    }
}

/// <summary>Buffered message body with APIM's consume-on-read semantics.</summary>
public sealed class MessageBody : IMessageBody
{
    private byte[] _content;

    public MessageBody(byte[]? content, string? contentType = null)
    {
        _content = content ?? Array.Empty<byte>();
        ContentType = contentType;
    }

    public string? ContentType { get; set; }
    public bool Consumed { get; private set; }

    public byte[] Bytes => Consumed ? Array.Empty<byte>() : _content;
    public string Text => Encoding.UTF8.GetString(Bytes);

    public void Replace(byte[] content)
    {
        _content = content;
        Consumed = false;
    }

    public void Replace(string content) => Replace(Encoding.UTF8.GetBytes(content));

    public T As<T>(bool preserveContent = false)
    {
        var bytes = Bytes;
        if (!preserveContent) Consumed = true;

        var type = typeof(T);
        object? result;
        if (type == typeof(byte[])) result = bytes;
        else
        {
            var text = Encoding.UTF8.GetString(bytes);
            if (type == typeof(string)) result = text;
            else if (type == typeof(JObject)) result = string.IsNullOrWhiteSpace(text) ? null : JObject.Parse(text);
            else if (type == typeof(JArray)) result = string.IsNullOrWhiteSpace(text) ? null : JArray.Parse(text);
            else if (type == typeof(JToken)) result = string.IsNullOrWhiteSpace(text) ? null : JToken.Parse(text);
            else if (type == typeof(XDocument)) result = string.IsNullOrWhiteSpace(text) ? null : XDocument.Parse(text);
            else if (type == typeof(XElement)) result = string.IsNullOrWhiteSpace(text) ? null : XElement.Parse(text);
            else if (type == typeof(XNode)) result = string.IsNullOrWhiteSpace(text) ? null : XDocument.Parse(text).Root;
            else throw new InvalidOperationException(
                $"Body.As<{type.Name}>() is not supported by APIM. Use byte[], string, JObject, JArray, JToken, XNode, XElement or XDocument.");
        }
        return (T)result!;
    }

    public IDictionary<string, IList<string>> AsFormUrlEncodedContent(bool preserveContent = false)
    {
        var text = As<string>(preserveContent);
        var dict = new Dictionary<string, IList<string>>(StringComparer.Ordinal);
        foreach (var pair in text.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=');
            var key = Uri.UnescapeDataString((idx < 0 ? pair : pair[..idx]).Replace('+', ' '));
            var value = idx < 0 ? string.Empty : Uri.UnescapeDataString(pair[(idx + 1)..].Replace('+', ' '));
            if (!dict.TryGetValue(key, out var list)) dict[key] = list = new List<string>();
            list.Add(value);
        }
        return dict;
    }
}

/// <summary>Case-insensitive mutable header bag exposed read-only to expressions.</summary>
public sealed class HeaderBag : Dictionary<string, string[]>, IHeaders
{
    public HeaderBag() : base(StringComparer.OrdinalIgnoreCase) { }

    public string GetValueOrDefault(string name) => GetValueOrDefault(name, null!);

    public string GetValueOrDefault(string name, string defaultValue)
        => TryGetValue(name, out var v) && v is { Length: > 0 } ? string.Join(",", v) : defaultValue;

    public HeaderBag(IEnumerable<KeyValuePair<string, string[]>> source) : this()
    {
        foreach (var (k, v) in source) this[k] = v;
    }

    public HeaderBag Clone() => new(this);
}

public sealed class MutableUrl : IUrl
{
    public string Scheme { get; set; } = "https";
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 443;
    public string Path { get; set; } = "/";
    public HeaderBag QueryValues { get; set; } = new();

    public IHeaders Query => QueryValues;

    public string QueryString => QueryValues.Count == 0
        ? string.Empty
        : "?" + string.Join("&", QueryValues.SelectMany(kv => kv.Value.Select(v =>
            Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(v))));

    public MutableUrl Clone() => new()
    {
        Scheme = Scheme, Host = Host, Port = Port, Path = Path,
        QueryValues = QueryValues.Clone()
    };

    public static MutableUrl From(Uri uri)
    {
        var url = new MutableUrl { Scheme = uri.Scheme, Host = uri.Host, Port = uri.Port, Path = uri.AbsolutePath };
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=');
            var key = Uri.UnescapeDataString(idx < 0 ? pair : pair[..idx]);
            var value = idx < 0 ? string.Empty : Uri.UnescapeDataString(pair[(idx + 1)..]);
            url.QueryValues[key] = url.QueryValues.TryGetValue(key, out var existing) ? existing.Append(value).ToArray() : new[] { value };
        }
        return url;
    }

    public override string ToString()
    {
        var defaultPort = (Scheme == "https" && Port == 443) || (Scheme == "http" && Port == 80);
        return $"{Scheme}://{Host}{(defaultPort ? "" : ":" + Port)}{Path}{QueryString}";
    }
}

public sealed class GatewayRequest : IRequest
{
    public MessageBody MutableBody { get; set; } = new(null);
    public IMessageBody Body => MutableBody;
    public X509Certificate2 Certificate => null!;
    public HeaderBag MutableHeaders { get; set; } = new();
    public IHeaders Headers => MutableHeaders;
    public string IpAddress { get; set; } = "127.0.0.1";
    public Dictionary<string, string> MutableMatchedParameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, string> MatchedParameters => MutableMatchedParameters;
    public string Method { get; set; } = "GET";
    public MutableUrl OriginalMutableUrl { get; set; } = new();
    public IUrl OriginalUrl => OriginalMutableUrl;
    public MutableUrl MutableUrl { get; set; } = new();
    public IUrl Url => MutableUrl;
}

public sealed class GatewayResponse : IResponse
{
    public MessageBody MutableBody { get; set; } = new(null);
    public IMessageBody Body => MutableBody;
    public HeaderBag MutableHeaders { get; set; } = new();
    public IHeaders Headers => MutableHeaders;
    public int StatusCode { get; set; } = 200;
    public string StatusReason { get; set; } = "OK";
}

public sealed record SimpleApi(
    string Id, string Name, string Path, IEnumerable<string> Protocols, Uri ServiceUrl,
    ISubscriptionKeyParameterNames SubscriptionKeyParameterNames, string Version, string Revision, bool IsCurrentRevision) : IApi;

public sealed record SimpleKeyNames(string Header, string Query) : ISubscriptionKeyParameterNames;

public sealed record SimpleOperation(string Id, string Method, string Name, string UrlTemplate) : IOperation;

public sealed record SimpleGroup(string Id, string Name) : IGroup;

public sealed record SimpleProduct(
    IEnumerable<IApi> Apis, bool ApprovalRequired, IEnumerable<IGroup> Groups, string Id, string Name,
    string State, int? SubscriptionLimit, bool SubscriptionRequired) : IProduct;

public sealed record SimpleSubscription(
    DateTime CreatedDate, DateTime? EndDate, string Id, string Key, string Name,
    string PrimaryKey, string SecondaryKey, DateTime? StartDate) : ISubscription;

public sealed record SimpleDeployment(
    string GatewayId, string Region, string ServiceId, string ServiceName,
    IReadOnlyDictionary<string, X509Certificate2> Certificates) : IDeployment;

public sealed record SimpleLastError(
    string Source, string Reason, string Message, string Scope, string Section, string Path, string PolicyId) : ILastError;

public sealed class GatewayContext : IContext
{
    private readonly DateTime _started = DateTime.UtcNow;
    private readonly Action<string> _trace;

    public GatewayContext(Action<string> trace)
    {
        _trace = trace;
    }

    public IApi Api { get; set; } = null!;
    public IDeployment Deployment { get; set; } = new SimpleDeployment(
        "managed", "local", "local", "local-studio-gateway", new Dictionary<string, X509Certificate2>());
    public TimeSpan Elapsed => DateTime.UtcNow - _started;
    public ILastError LastError { get; set; } = null!;
    public IOperation Operation { get; set; } = null!;
    public IProduct Product { get; set; } = null!;
    public GatewayRequest MutableRequest { get; } = new();
    public IRequest Request => MutableRequest;
    public Guid RequestId { get; } = Guid.NewGuid();
    public GatewayResponse MutableResponse { get; set; } = new();
    public IResponse Response => MutableResponse;
    public ISubscription Subscription { get; set; } = null!;
    public DateTime Timestamp { get; } = DateTime.UtcNow;
    public bool Tracing => true;
    public IUser User { get; set; } = null!;
    public VariableBag MutableVariables { get; } = new();
    public IVariables Variables => MutableVariables;
    public void Trace(string message) => _trace(message);

    /// <summary>Which message the current section targets (inbound → request, else → response).</summary>
    public string Section { get; set; } = "inbound";
}

public sealed class VariableBag : Dictionary<string, object>, IVariables
{
    public VariableBag() : base(StringComparer.Ordinal) { }

    public object GetValueOrDefault(string name) => TryGetValue(name, out var v) ? v : null!;

    public object GetValueOrDefault(string name, object defaultValue) => TryGetValue(name, out var v) && v != null ? v : defaultValue;

    public T GetValueOrDefault<T>(string name) => GetValueOrDefault(name, default(T)!);

    public T GetValueOrDefault<T>(string name, T defaultValue)
    {
        if (!TryGetValue(name, out var value) || value is null) return defaultValue;
        if (value is T typed) return typed;
        try
        {
            var target = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
            if (value is IConvertible && typeof(IConvertible).IsAssignableFrom(target))
            {
                return (T)Convert.ChangeType(value, target, System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        catch
        {
            // APIM returns the default when the stored value can't be converted
        }
        return defaultValue;
    }
}

public static class VariableTypes
{
    // APIM only allows these types to be stored in context.Variables.
    private static readonly HashSet<Type> Allowed = new()
    {
        typeof(bool), typeof(byte), typeof(char), typeof(DateTime), typeof(decimal), typeof(double),
        typeof(float), typeof(Guid), typeof(short), typeof(int), typeof(long), typeof(sbyte),
        typeof(string), typeof(TimeSpan), typeof(ushort), typeof(uint), typeof(ulong), typeof(Uri),
        typeof(byte[]), typeof(char[]), typeof(string[]), typeof(int[]),
        typeof(JObject), typeof(JArray), typeof(JToken), typeof(JValue), typeof(JProperty), typeof(JConstructor), typeof(JRaw),
        typeof(XDocument), typeof(XElement), typeof(XAttribute), typeof(XNode),
        typeof(Jwt), typeof(BasicAuthCredentials)
    };

    public static bool IsAllowed(object? value)
    {
        if (value is null) return true;
        var t = value.GetType();
        return Allowed.Contains(t) || value is IResponse || value is IRequest || value is JToken || value is XNode;
    }

    public static string Describe(object? value) => value switch
    {
        null => "null",
        string s => JsonConvert.ToString(s),
        JToken j => j.ToString(Formatting.None),
        IResponse r => $"IResponse {{ StatusCode = {r.StatusCode} }}",
        Jwt j => $"Jwt {{ Subject = {j.Subject}, Issuer = {j.Issuer} }}",
        bool b => b ? "true" : "false",
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? value.GetType().Name
    };
}
