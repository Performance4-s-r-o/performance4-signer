using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Performance4Signer;

/// <summary>
/// The app signs nothing but the signed attributes of a document signature made for the chosen
/// certificate, so an approved website cannot turn it into a tool that signs arbitrary data.
/// </summary>
public static class SignedAttributes
{
    private const string ContentType = "1.2.840.113549.1.9.3";
    private const string MessageDigest = "1.2.840.113549.1.9.4";
    private const string SigningCertificateV2 = "1.2.840.113549.1.9.16.2.47";
    private const string Data = "1.2.840.113549.1.7.1";
    private const string Sha256 = "2.16.840.1.101.3.4.2.1";

    public static bool AreForDocumentSignedWith(byte[] der, X509Certificate2 certificate)
    {
        try
        {
            var reader = new AsnReader(der, AsnEncodingRules.DER, new AsnReaderOptions { SkipSetSortOrderVerification = true });
            var attributes = reader.ReadSetOf();
            reader.ThrowIfNotEmpty();

            var seen = new HashSet<string>();
            while (attributes.HasData)
            {
                var attribute = attributes.ReadSequence();
                var oid = attribute.ReadObjectIdentifier();
                var values = attribute.ReadSetOf();
                attribute.ThrowIfNotEmpty();
                if (!seen.Add(oid)) return false;

                var valid = oid switch
                {
                    ContentType => values.ReadObjectIdentifier() == Data,
                    MessageDigest => values.ReadOctetString().Length == SHA256.HashSizeInBytes,
                    SigningCertificateV2 => PointsTo(values.ReadSequence(), certificate),
                    _ => false,
                };
                if (!valid) return false;
                values.ThrowIfNotEmpty();
            }
            return seen.Contains(ContentType) && seen.Contains(MessageDigest) && seen.Contains(SigningCertificateV2);
        }
        catch (AsnContentException)
        {
            return false;
        }
    }

    // SigningCertificateV2 ::= SEQUENCE { certs SEQUENCE OF ESSCertIDv2, policies OPTIONAL }; the first one is the signer.
    private static bool PointsTo(AsnReader signingCertificate, X509Certificate2 certificate)
    {
        var id = signingCertificate.ReadSequence().ReadSequence();
        if (id.PeekTag().HasSameClassAndValue(Asn1Tag.Sequence) && id.ReadSequence().ReadObjectIdentifier() != Sha256)
            return false;
        return id.ReadOctetString().AsSpan().SequenceEqual(SHA256.HashData(certificate.RawData));
    }
}
