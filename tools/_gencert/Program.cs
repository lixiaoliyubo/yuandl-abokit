using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

var rsa = RSA.Create(2048);
var req = new CertificateRequest("CN=Test Cert, O=Yuandl", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(365));
var pem = cert.ExportCertificatePem();
var derBase64 = Convert.ToBase64String(cert.Export(X509ContentType.Cert));
System.IO.File.WriteAllText("cert.pem", pem);
System.IO.File.WriteAllText("cert.b64", derBase64);
Console.WriteLine("generated");
