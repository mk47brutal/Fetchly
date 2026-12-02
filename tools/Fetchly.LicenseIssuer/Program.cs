using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

const string prefix = "FCL1";
const string privateKeyDefault = "fetchly-license-private.pem";

var map = ParseArgs(args);
if (args.Length == 0 || map.ContainsKey("help"))
{
    Console.WriteLine("Fetchly license issuer");
    Console.WriteLine("  --init-keys [--private-key FILE] [--public-key FILE]");
    Console.WriteLine("  --customer NAME --days DAYS [--key-id ID] [--private-key FILE]");
    Console.WriteLine("  DAYS=0 creates a perpetual license.");
    return;
}

var privatePath = Get(map, "private-key", privateKeyDefault);
if (map.ContainsKey("init-keys"))
{
    using var rsa = RSA.Create(2048);
    File.WriteAllText(privatePath, rsa.ExportRSAPrivateKeyPem(), new UTF8Encoding(false));
    var publicPath = Get(map, "public-key", "fetchly-license-public.pem");
    File.WriteAllText(publicPath, rsa.ExportSubjectPublicKeyInfoPem(), new UTF8Encoding(false));
    Console.WriteLine($"Created private key: {Path.GetFullPath(privatePath)}");
    Console.WriteLine($"Created public key:  {Path.GetFullPath(publicPath)}");
    return;
}

var customer = Get(map, "customer", "").Trim();
if (customer.Length == 0) throw new ArgumentException("--customer is required.");
if (!int.TryParse(Get(map, "days", "0"), out var days) || days < 0)
    throw new ArgumentException("--days must be 0 or a positive integer.");
if (!File.Exists(privatePath))
    throw new FileNotFoundException($"Private signing key not found: {privatePath}. Run --init-keys first.", privatePath);

var issuedAt = DateTimeOffset.UtcNow;
DateTimeOffset? expiresAt = days == 0 ? null : issuedAt.AddDays(days);
var payload = new Payload("Fetchly", customer, issuedAt, expiresAt,
    Get(map, "key-id", Guid.NewGuid().ToString("N")));

var json = JsonSerializer.SerializeToUtf8Bytes(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));
using var signer = RSA.Create();
signer.ImportFromPem(File.ReadAllText(privatePath));
var signature = signer.SignData(json, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
Console.WriteLine($"{prefix}.{B64(json)}.{B64(signature)}");

static string B64(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
static string Get(Dictionary<string,string?> map, string key, string fallback) =>
    map.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value! : fallback;

static Dictionary<string,string?> ParseArgs(string[] values)
{
    var result = new Dictionary<string,string?>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < values.Length; i++)
    {
        if (!values[i].StartsWith("--", StringComparison.Ordinal)) continue;
        var key = values[i][2..];
        if (key is "help" or "init-keys") { result[key] = "true"; continue; }
        result[key] = i + 1 < values.Length && !values[i + 1].StartsWith("--") ? values[++i] : "";
    }
    return result;
}

record Payload(
    [property: JsonPropertyName("product")] string Product,
    [property: JsonPropertyName("customer")] string Customer,
    [property: JsonPropertyName("issuedAt")] DateTimeOffset IssuedAt,
    [property: JsonPropertyName("expiresAt")] DateTimeOffset? ExpiresAt,
    [property: JsonPropertyName("keyId")] string KeyId);
