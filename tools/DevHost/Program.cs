// Test page: a real presign and sign by the code of dotnet-signing-server, without its database and tokens.
using System.Collections.Concurrent;
using DotNetSigningServer.Models;
using DotNetSigningServer.Services;
using iText.Kernel.Pdf;
using iText.Layout.Element;
using iText.Signatures;

var app = WebApplication.CreateBuilder(args).Build();
var signing = new PdfSigningService();
var presigned = new ConcurrentDictionary<string, (string Path, string Certificate)>();

Stream Asset(string name) => typeof(Program).Assembly.GetManifestResourceStream(name)!;
app.MapGet("/", () => Results.Stream(Asset("index.html"), "text/html; charset=utf-8"));
app.MapGet("/performance4-signer.js", () => Results.Stream(Asset("performance4-signer.js"), "text/javascript"));

app.MapPost("/presign", (Presign body) =>
{
    using var pdf = new MemoryStream();
    using (var document = new iText.Layout.Document(new PdfDocument(new PdfWriter(pdf)))) document.Add(new Paragraph(body.Name));
    var (path, hashToSign) = signing.HandlePreSign(new PreSignInput
    {
        PdfContent = Convert.ToBase64String(pdf.ToArray()),
        CertificatePem = body.CertificatePem,
        Reason = "Test",
        Location = "Test",
        SignRect = new SignRect { X = 50, Y = 50, Width = 200, Height = 60 },
        SignPageNumber = 1,
    }, "Signature1");
    var id = Guid.NewGuid().ToString("N");
    presigned[id] = (path, body.CertificatePem);
    return Results.Json(new { id, hashToSign });
});

app.MapPost("/sign", (Sign body) =>
{
    if (!presigned.TryRemove(body.Id, out var item)) return Results.NotFound();
    var signed = signing.HandleSign(new SignInput { Id = body.Id, SignedHash = body.SignedHash }, item.Path, item.Certificate, "Signature1");
    File.Delete(item.Path);
    using var reader = new PdfDocument(new PdfReader(new MemoryStream(Convert.FromBase64String(signed))));
    var valid = new SignatureUtil(reader).ReadSignatureData("Signature1").VerifySignatureIntegrityAndAuthenticity();
    return Results.Json(new { valid, pdf = signed });
});

app.Run("http://localhost:5055");

record Presign(string Name, string CertificatePem);
record Sign(string Id, string SignedHash);
