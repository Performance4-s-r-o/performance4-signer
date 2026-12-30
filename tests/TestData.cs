using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Performance4Signer.Tests;

internal static class TestData
{
    public static X509Certificate2 Rsa(X509KeyUsageFlags usage = X509KeyUsageFlags.DigitalSignature, int days = 30, X509Extension? extension = null)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=RSA signer", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        if (extension is not null) request.CertificateExtensions.Add(extension);
        return SelfSigned(request, usage, days);
    }

    public static X509Certificate2 Ec()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return SelfSigned(new CertificateRequest("CN=EC signer", key, HashAlgorithmName.SHA256), X509KeyUsageFlags.NonRepudiation, 30);
    }

    private static X509Certificate2 SelfSigned(CertificateRequest request, X509KeyUsageFlags usage, int days)
    {
        request.CertificateExtensions.Add(new X509KeyUsageExtension(usage, true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-60), DateTimeOffset.UtcNow.AddDays(days));
    }

    /// <summary>What presign returns as hashToSign.</summary>
    public static byte[] Attributes(X509Certificate2 certificate, string contentType = "1.2.840.113549.1.7.1",
        int digestLength = 32, bool withCertificate = true, string? extraOid = null)
    {
        var w = new AsnWriter(AsnEncodingRules.DER);
        using (w.PushSetOf())
        {
            Attribute(w, "1.2.840.113549.1.9.3", () => w.WriteObjectIdentifier(contentType));
            Attribute(w, "1.2.840.113549.1.9.4", () => w.WriteOctetString(new byte[digestLength]));
            if (withCertificate)
                Attribute(w, "1.2.840.113549.1.9.16.2.47", () =>
                {
                    using (w.PushSequence()) using (w.PushSequence()) using (w.PushSequence())
                        w.WriteOctetString(SHA256.HashData(certificate.RawData));
                });
            if (extraOid is not null) Attribute(w, extraOid, () => w.WriteOctetString([1]));
        }
        return w.Encode();
    }

    private static void Attribute(AsnWriter w, string oid, Action value)
    {
        using (w.PushSequence())
        {
            w.WriteObjectIdentifier(oid);
            using (w.PushSetOf()) value();
        }
    }
}
