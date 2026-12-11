using System;
using System.IO;
using System.Text;
using Xunit;
using AnotherViewer.Core.Updates;

namespace AnotherViewer.Tests
{
    public class UpdateSignatureTests
    {
        private static MemoryStream Data(string s) => new(Encoding.UTF8.GetBytes(s));

        [Fact]
        public void SignThenVerify_RoundTrips()
        {
            var (priv, pub) = UpdateSignature.CreateKeyPair();
            var sig = UpdateSignature.Sign(Data("zip bytes"), priv);

            Assert.Equal(64, Convert.FromBase64String(sig).Length);   // IEEE P1363: r||s, 32 bytes each
            Assert.True(UpdateSignature.Verify(Data("zip bytes"), sig, new[] { pub }));
        }

        [Fact]
        public void Verify_OtherData_False()
        {
            var (priv, pub) = UpdateSignature.CreateKeyPair();
            var sig = UpdateSignature.Sign(Data("zip bytes"), priv);
            Assert.False(UpdateSignature.Verify(Data("other bytes"), sig, new[] { pub }));
        }

        [Fact]
        public void Verify_OtherKey_False()
        {
            var (priv, _) = UpdateSignature.CreateKeyPair();
            var (_, otherPub) = UpdateSignature.CreateKeyPair();
            var sig = UpdateSignature.Sign(Data("zip bytes"), priv);
            Assert.False(UpdateSignature.Verify(Data("zip bytes"), sig, new[] { otherPub }));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("not base64 !!!")]
        [InlineData("AAAA")]                                                       // valid base64, wrong length
        [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA==")]   // too long
        [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA==")]
        public void Verify_GarbageSignature_FalseNoThrow(string garbage)
        {
            var (_, pub) = UpdateSignature.CreateKeyPair();
            Assert.False(UpdateSignature.Verify(Data("x"), garbage, new[] { pub }));
        }

        [Fact]
        public void Verify_GarbagePublicKey_FalseNoThrow()
        {
            var (priv, _) = UpdateSignature.CreateKeyPair();
            var sig = UpdateSignature.Sign(Data("x"), priv);
            Assert.False(UpdateSignature.Verify(Data("x"), sig, new[] { "not a key" }));
        }

        [Fact]
        public void Verify_EmptyKeyList_False()
        {
            var (priv, _) = UpdateSignature.CreateKeyPair();
            var sig = UpdateSignature.Sign(Data("x"), priv);
            Assert.False(UpdateSignature.Verify(Data("x"), sig, Array.Empty<string>()));
        }

        [Fact]
        public void Verify_AnyOfSeveralKeys_True()
        {
            var (priv, pub) = UpdateSignature.CreateKeyPair();
            var (_, otherPub) = UpdateSignature.CreateKeyPair();
            var sig = UpdateSignature.Sign(Data("x"), priv);
            Assert.True(UpdateSignature.Verify(Data("x"), sig, new[] { otherPub, "garbage", pub }));
        }

        [Fact]
        public void TrustedKeys_HasTheMaintainerKey()
        {
            Assert.NotEmpty(UpdateSignature.TrustedKeys);
            foreach (var key in UpdateSignature.TrustedKeys)
            {
                using var ecdsa = System.Security.Cryptography.ECDsa.Create();
                ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out var read);
                Assert.Equal(Convert.FromBase64String(key).Length, read);
                Assert.Equal(256, ecdsa.KeySize);
                Assert.Equal(System.Security.Cryptography.ECCurve.NamedCurves.nistP256.Oid.Value, ecdsa.ExportParameters(false).Curve.Oid.Value);
            }
        }
    }
}
