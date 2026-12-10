using System;
using System.IO;
using System.Text;
using Xunit;
using AnotherViewer.Core.Updates;
using AnotherViewer.Research;

namespace AnotherViewer.Tests
{
    public class ResearchKeygenTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "av-keygen-" + Guid.NewGuid().ToString("N"));
        public ResearchKeygenTests() { Directory.CreateDirectory(_dir); }
        public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

        [Fact]
        public void Keygen_WritesPem_PrintsPublicKey_DoesNotOverwrite()
        {
            var file = Path.Combine(_dir, "key.pem");
            var stdout = new StringWriter();
            var stderr = new StringWriter();

            Assert.Equal(0, KeyGenCommand.Run(new[] { "--out", file }, stdout, stderr));

            var pem = File.ReadAllText(file);
            Assert.Contains("BEGIN PRIVATE KEY", pem);
            var body = pem.Replace("-----BEGIN PRIVATE KEY-----", "").Replace("-----END PRIVATE KEY-----", "").Replace("\r", "").Replace("\n", "");
            var output = stdout.ToString() + stderr.ToString();
            Assert.DoesNotContain(body, output);                       // the private key is never printed
            Assert.DoesNotContain("PRIVATE KEY", output);
            Assert.Contains("Public key (paste into UpdateSignature.TrustedKeys):", output);
            Assert.Contains("Get-Content -Raw", output);
            Assert.Contains("gh secret set RELEASE_SIGNING_KEY", output);

            // the printed public key belongs to the written private key
            var publicKey = output.Split('\n')[1].Trim();
            using var data = new MemoryStream(Encoding.UTF8.GetBytes("x"));
            var sig = UpdateSignature.Sign(data, pem);
            data.Position = 0;
            Assert.True(UpdateSignature.Verify(data, sig, new[] { publicKey }));

            // second run refuses and leaves the file alone
            var before = File.ReadAllText(file);
            var stderr2 = new StringWriter();
            Assert.NotEqual(0, KeyGenCommand.Run(new[] { "--out", file }, new StringWriter(), stderr2));
            Assert.Equal(before, File.ReadAllText(file));
            Assert.Contains("already exists", stderr2.ToString());
        }

        [Fact]
        public void Keygen_WithoutOut_IsAUsageError()
        {
            var stderr = new StringWriter();
            Assert.NotEqual(0, KeyGenCommand.Run(Array.Empty<string>(), new StringWriter(), stderr));
            Assert.Contains("--out", stderr.ToString());
        }
    }
}
