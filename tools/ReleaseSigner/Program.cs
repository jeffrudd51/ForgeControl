// ForgeControl release signer.
//
//   keygen <private-key.pem>        make a new ECDSA P-256 key; prints the public key to paste into UpdateFeed.cs
//   sign   <private-key.pem> <file> write <file>.sig (base64 signature of the file's exact bytes)
//   verify <public-key-base64> <file>
//
// The private key never leaves the release PC. ForgeControl only installs an update whose latest.json carries a valid
// signature from it, and whose download matches the SHA-256 in that signed latest.json.

using System.Security.Cryptography;

static int Usage()
{
    Console.Error.WriteLine("usage: ReleaseSigner keygen <key.pem> | sign <key.pem> <file> | verify <public-key> <file>");
    return 2;
}

if (args.Length < 2) return Usage();

switch (args[0])
{
    case "keygen":
    {
        if (File.Exists(args[1])) { Console.Error.WriteLine($"{args[1]} already exists; not overwriting it."); return 1; }
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
        File.WriteAllText(args[1], key.ExportPkcs8PrivateKeyPem());
        Console.WriteLine(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
        return 0;
    }
    case "sign" when args.Length == 3:
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(File.ReadAllText(args[1]));
        var sig = key.SignData(File.ReadAllBytes(args[2]), HashAlgorithmName.SHA256);
        File.WriteAllText(args[2] + ".sig", Convert.ToBase64String(sig));
        Console.WriteLine(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
        return 0;
    }
    case "verify" when args.Length == 3:
    {
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(args[1]), out _);
        var ok = key.VerifyData(File.ReadAllBytes(args[2]), Convert.FromBase64String(File.ReadAllText(args[2] + ".sig").Trim()), HashAlgorithmName.SHA256);
        Console.WriteLine(ok ? "valid" : "INVALID");
        return ok ? 0 : 1;
    }
    default:
        return Usage();
}
