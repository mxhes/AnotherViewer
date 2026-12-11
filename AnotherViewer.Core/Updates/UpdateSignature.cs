using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace AnotherViewer.Core.Updates
{
    /// <summary>Thrown when a downloaded update is not signed by a trusted key. The message is shown to the user.</summary>
    public sealed class UpdateSignatureException(string message) : Exception(message)
    {
        public const string RefusalText = "This update is not signed by the AnotherViewer maintainer and was not installed.";
        public UpdateSignatureException() : this(RefusalText) { }
    }

    /// <summary>
    /// ECDSA P-256 / SHA-256 signatures over a release zip. The signature is the base64 of the IEEE P1363 (r||s, 64 bytes)
    /// form. The release workflow signs with the private key held as a GitHub secret; the viewer carries the public keys.
    /// </summary>
    public static class UpdateSignature
    {
        private const int SignatureLength = 64;
        private static readonly DSASignatureFormat Format = DSASignatureFormat.IeeeP1363FixedFieldConcatenation;

        /// <summary>
        /// SubjectPublicKeyInfo (base64) of every key whose signature is accepted. Empty means every update is refused,
        /// never "accept all". To rotate: add the new key one release before signing with it.
        /// </summary>
        public static IReadOnlyList<string> TrustedKeys { get; } = new[]
        {
            // Maintainer release key, created 2026-12-11 (private half is the RELEASE_SIGNING_KEY secret)
            "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEfPLBzcV0sRDDYkGaZCHd4xTXXGw7o9iUu7b8M2/iEtXyeAa/VSIQwc2UZRaipQUUZXahSHnfyZemvqPEU+o7Ig==",
        };

        /// <summary>Signs the stream with a PKCS#8 PEM private key; returns the base64 signature.</summary>
        public static string Sign(Stream data, string privateKeyPem)
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(privateKeyPem);
            return Convert.ToBase64String(ecdsa.SignData(data, HashAlgorithmName.SHA256, Format));
        }

        /// <summary>True when the signature is valid for the data under any of the keys. Malformed input gives false, never an exception.</summary>
        public static bool Verify(Stream data, string signatureBase64, IReadOnlyList<string> publicKeys)
        {
            try
            {
                if (publicKeys.Count == 0)
                    return false;
                var signature = Convert.FromBase64String((signatureBase64 ?? string.Empty).Trim());
                if (signature.Length != SignatureLength)
                    return false;
                var hash = SHA256.HashData(data);
                foreach (var key in publicKeys)
                {
                    try
                    {
                        using var ecdsa = ECDsa.Create();
                        ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out _);
                        if (ecdsa.VerifyHash(hash, signature, Format))
                            return true;
                    }
                    catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
                    {
                        // an unusable key never verifies anything; try the others
                    }
                }
                return false;
            }
            catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException or IOException)
            {
                return false;
            }
        }

        /// <summary>A fresh P-256 key pair: the private key as PKCS#8 PEM and the public key as SubjectPublicKeyInfo base64.</summary>
        public static (string PrivateKeyPem, string PublicKeyBase64) CreateKeyPair()
        {
            using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            return (ecdsa.ExportPkcs8PrivateKeyPem(), Convert.ToBase64String(ecdsa.ExportSubjectPublicKeyInfo()));
        }
    }
}
