using AnotherViewer.Core.Updates;

namespace AnotherViewer.Research
{
    /// <summary>
    /// <c>keygen --out file</c>: makes a release signing key pair. The private key (PKCS#8 PEM) goes only into the file
    /// and is never printed; the public key is printed for pasting into <c>UpdateSignature.TrustedKeys</c>.
    /// </summary>
    public static class KeyGenCommand
    {
        public static int Run(string[] args, TextWriter output, TextWriter error)
        {
            string? file = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--out" && i + 1 < args.Length)
                    file = args[++i];
                else
                {
                    error.WriteLine($"Unexpected argument '{args[i]}'. usage: keygen --out <file>");
                    return 1;
                }
            }
            if (string.IsNullOrWhiteSpace(file))
            {
                error.WriteLine("usage: keygen --out <file>   (the private key is written there; it is never printed)");
                return 1;
            }

            var path = Path.GetFullPath(file);
            var (privateKeyPem, publicKey) = UpdateSignature.CreateKeyPair();
            try
            {
                using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false));
                writer.Write(privateKeyPem);
            }
            catch (IOException) when (File.Exists(path))
            {
                error.WriteLine($"{path} already exists; it was not overwritten. Choose another file name.");
                return 1;
            }

            output.WriteLine("Public key (paste into UpdateSignature.TrustedKeys):");
            output.WriteLine(publicKey);
            output.WriteLine();
            output.WriteLine($"Private key written to {path}. Store it as the repository secret, then delete the file:");
            output.WriteLine($"  Get-Content -Raw \"{path}\" | gh secret set RELEASE_SIGNING_KEY");
            output.WriteLine("then delete the file (or keep it only in a password manager).");
            return 0;
        }
    }
}
