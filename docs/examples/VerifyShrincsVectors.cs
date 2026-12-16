#:property PublishAot=false
#:project ../../NBitcoin/NBitcoin.csproj
using Microsoft.VisualBasic.FileIO;
using NBitcoin.Crypto;

if (args.Length != 1)
    throw new ArgumentException("Provide the upstream vectors directory.");

var accepted = Check("signatures_valid.csv", true);
var rejected = Check("signatures_invalid.csv", false);
if (accepted != (9, 0) || rejected != (140, 9))
    throw new Exception($"Unexpected vector counts: {accepted}, {rejected}");
Console.WriteLine("Accepted 9 valid signatures and rejected 140 negative vectors (9 malformed keys).");

(int rows, int malformedKeys) Check(string file, bool expected)
{
    using var csv = new TextFieldParser(Path.Combine(args[0], file));
    csv.SetDelimiters(",");
    csv.ReadFields();
    int rows = 0, malformedKeys = 0;
    while (csv.ReadFields() is { } row)
    {
        rows++;
        if (!ShrincsPublicKey.TryCreate(Convert.FromHexString(row[1]), out var key))
        {
            if (expected)
                throw new FormatException($"Invalid public key in {file}, row {rows + 1}");
            malformedKeys++;
            continue;
        }

        if (key.Verify(Convert.FromHexString(row[2]), Convert.FromHexString(row[6]),
                       Convert.FromHexString(row[3])) != expected)
            throw new Exception($"Unexpected verification result in {file}, row {rows + 1}");
    }

    return (rows, malformedKeys);
}
