using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using ChatServer.Services;

namespace ChatServer.Security;

// Phones only trust HTTPS if they trust whoever signed the certificate. Public
// certificate authorities don't sign LAN addresses like 192.168.1.15, so the server
// makes its own small certificate authority (CA). Each phone installs the CA once,
// then trusts every certificate it signs.
//
//   chat-data/certs/ca.pfx      our CA (kept, so phones only install it once)
//   chat-data/certs/server.pfx  the HTTPS certificate, re-made if the laptop's IP changes
public class TlsCertificates
{
    private const string PfxPassword = "csen503-local";

    public X509Certificate2 ServerCertificate { get; }
    public X509Certificate2 CaCertificate { get; }

    public TlsCertificates(string folder)
    {
        Directory.CreateDirectory(folder);
        var caPath = Path.Combine(folder, "ca.pfx");
        var serverPath = Path.Combine(folder, "server.pfx");

        CaCertificate = File.Exists(caPath) ? Load(caPath) : Save(CreateCa(), caPath);

        var ips = NetworkInfo.LanIPv4Addresses();
        var server = File.Exists(serverPath) ? Load(serverPath) : null;
        if (server is null || !StillGood(server, ips))
            server = Save(CreateServerCertificate(ips), serverPath);
        ServerCertificate = server;
    }

    public string CaPem()
    {
        var b64 = Convert.ToBase64String(CaCertificate.RawData, Base64FormattingOptions.InsertLineBreaks);
        return $"-----BEGIN CERTIFICATE-----\n{b64}\n-----END CERTIFICATE-----\n";
    }

    private X509Certificate2 CreateCa()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=CSEN 503 Chat Local CA, O=CSEN 503 Team", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

        var now = DateTimeOffset.UtcNow;
        return request.CreateSelfSigned(now.AddDays(-1), now.AddYears(5));
    }

    private X509Certificate2 CreateServerCertificate(IEnumerable<string> ips)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=CSEN 503 Chat Server", key, HashAlgorithmName.SHA256);

        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        foreach (var ip in ips) names.AddIpAddress(IPAddress.Parse(ip));
        request.CertificateExtensions.Add(names.Build());

        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));   // server authentication
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(CaCertificate, true, false));

        // Apple refuses server certificates valid for more than 825 days, so keep it to a year.
        var now = DateTimeOffset.UtcNow;
        var serial = RandomNumberGenerator.GetBytes(16);
        serial[0] &= 0x7F;
        using var signed = request.Create(CaCertificate, now.AddDays(-1), now.AddDays(365), serial);
        return signed.CopyWithPrivateKey(key);
    }

    private bool StillGood(X509Certificate2 server, List<string> ips)
    {
        if (server.NotAfter < DateTime.Now.AddDays(14)) return false;
        if (server.Issuer != CaCertificate.Subject) return false;

        var san = server.Extensions.OfType<X509SubjectAlternativeNameExtension>().FirstOrDefault();
        if (san is null) return false;
        var covered = san.EnumerateIPAddresses().Select(a => a.ToString()).ToHashSet();
        return ips.All(covered.Contains);
    }

    // Saving and re-loading as .pfx also keeps the private key usable on macOS.
    private static X509Certificate2 Save(X509Certificate2 cert, string path)
    {
        File.WriteAllBytes(path, cert.Export(X509ContentType.Pkcs12, PfxPassword));
        return Load(path);
    }

    private static X509Certificate2 Load(string path) =>
        new(File.ReadAllBytes(path), PfxPassword, X509KeyStorageFlags.Exportable);
}
