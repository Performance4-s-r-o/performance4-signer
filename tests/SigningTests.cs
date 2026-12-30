using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Performance4Signer.Tests;

public class SigningTests
{
    [Fact]
    public void Only_attributes_of_a_document_signature_for_this_certificate_are_accepted()
    {
        using var mine = TestData.Ec();
        using var other = TestData.Ec();
        Assert.True(SignedAttributes.AreForDocumentSignedWith(TestData.Attributes(mine), mine));

        Assert.False(SignedAttributes.AreForDocumentSignedWith(TestData.Attributes(other), mine));
        Assert.False(SignedAttributes.AreForDocumentSignedWith(TestData.Attributes(mine, contentType: "1.2.840.113549.1.7.2"), mine));
        Assert.False(SignedAttributes.AreForDocumentSignedWith(TestData.Attributes(mine, digestLength: 20), mine));
        Assert.False(SignedAttributes.AreForDocumentSignedWith(TestData.Attributes(mine, withCertificate: false), mine));
        Assert.False(SignedAttributes.AreForDocumentSignedWith(TestData.Attributes(mine, extraOid: "1.2.3.4"), mine));
        Assert.False(SignedAttributes.AreForDocumentSignedWith([.. TestData.Attributes(mine), 0], mine));
        Assert.False(SignedAttributes.AreForDocumentSignedWith(new byte[32], mine));
        Assert.False(SignedAttributes.AreForDocumentSignedWith([], mine));
    }

    [Fact]
    public void Rsa_is_pkcs1_and_ecdsa_is_der()
    {
        byte[] data = [1, 2, 3];
        using var rsa = TestData.Rsa();
        Assert.True(rsa.GetRSAPublicKey()!.VerifyData(data, Certificates.Sign(rsa, data), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        using var ec = TestData.Ec();
        Assert.True(ec.GetECDsaPublicKey()!.VerifyData(data, Certificates.Sign(ec, data), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
    }

    [Fact]
    public void Unusable_certificates_say_why()
    {
        using var usable = TestData.Rsa();
        Assert.Equal(CertificateState.Usable, Certificates.StateOf(usable));
        using var expired = TestData.Rsa(days: -1);
        Assert.Equal(CertificateState.Expired, Certificates.StateOf(expired));
        using var encryption = TestData.Rsa(X509KeyUsageFlags.KeyEncipherment);
        Assert.Equal(CertificateState.NotForSigning, Certificates.StateOf(encryption));
        using var developer = TestData.Rsa(extension: new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.3")], true));
        Assert.Equal(CertificateState.NotForSigning, Certificates.StateOf(developer));
        using var mail = TestData.Rsa(extension: new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.4")], false));
        Assert.Equal(CertificateState.Usable, Certificates.StateOf(mail));
        using var authority = TestData.Rsa(extension: new X509BasicConstraintsExtension(true, false, 0, true));
        Assert.Equal(CertificateState.NotForSigning, Certificates.StateOf(authority));
        Assert.False(Certificates.IsForeignAuthority(authority));
        using var foreign = X509CertificateLoader.LoadCertificate(authority.RawData);
        Assert.True(Certificates.IsForeignAuthority(foreign));
        using var damaged = TestData.Rsa(extension: new X509Extension("2.5.29.19", [1, 2, 3], false));
        Assert.Equal(CertificateState.NotForSigning, Certificates.StateOf(damaged));
        using var publicOnly = X509CertificateLoader.LoadCertificate(usable.RawData);
        Assert.Equal(CertificateState.NoPrivateKey, Certificates.StateOf(publicOnly));
        Assert.False(Certificates.IsForeignAuthority(publicOnly));
    }

    [Fact]
    public void Settings_survive_a_restart_and_a_damaged_file_forgets_allowed_sites()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "settings.json");
        Settings.Load(path).Update(s => { s.AllowedSites.Add("https://a.cz"); s.BlockedSites.Add("https://b.cz"); });
        Assert.True(Settings.Load(path).IsAllowed("https://a.cz"));
        Assert.True(Settings.Load(path).IsBlocked("https://b.cz"));
        File.WriteAllText(path, "{");
        Assert.False(Settings.Load(path).IsAllowed("https://a.cz"));
        File.WriteAllText(path, """{"AllowedSites":null,"BlockedSites":null,"Language":"xx!"}""");
        Assert.False(Settings.Load(path).IsBlocked("https://a.cz"));
        Assert.Null(Settings.Load(path).Language);

        File.WriteAllText(path, """{"BlockedSites":["https://b.cz","foo",null]}""");
        Assert.Equal(["https://b.cz"], Settings.Load(path).BlockedSites);
        Settings unread;
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) unread = Settings.Load(path);
        Assert.Throws<IOException>(() => unread.Update(s => s.Language = "cs"));
        Assert.True(Settings.Load(path).IsBlocked("https://b.cz"));
    }

    [Fact]
    public void Short_rsa_signature_is_padded_to_the_key_length()
    {
        Assert.Equal([0, 1, 2], Certificates.PadToKeyLength([1, 2], 24));
        Assert.Equal([1, 2, 3], Certificates.PadToKeyLength([1, 2, 3], 24));
    }
}
