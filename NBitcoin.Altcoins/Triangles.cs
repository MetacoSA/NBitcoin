using System;
using NBitcoin.DataEncoders;

namespace NBitcoin.Altcoins
{
    /// <summary>
    /// Offline legacy mainnet address and amount helpers for Cryptographic Triangles.
    /// Not an INetworkSet: TRI has six decimal places and distinct consensus rules.
    /// </summary>
    public static class Triangles
    {
        public const string CryptoCode = "TRI";
        public const int CoinType = 2223;
        public const long UnitsPerCoin = 1000000;
        public const long MaxAtomicUnits = 2222222L * UnitsPerCoin;
        private const byte PubKeyPrefix = 65;
        private const byte ScriptPrefix = 28;

        public static string GetReceivingAddress(PubKey publicKey)
        {
            if (publicKey == null) throw new ArgumentNullException(nameof(publicKey));
            return EncodeAddress(publicKey.Hash.ScriptPubKey);
        }

        public static string EncodeAddress(Script script)
        {
            if (script == null) throw new ArgumentNullException(nameof(script));
            byte[] bytes = script.ToBytes();
            byte prefix;
            int offset;
            if (bytes.Length == 25 && bytes[0] == 0x76 && bytes[1] == 0xa9 &&
                bytes[2] == 0x14 && bytes[23] == 0x88 && bytes[24] == 0xac)
            {
                prefix = PubKeyPrefix;
                offset = 3;
            }
            else if (bytes.Length == 23 && bytes[0] == 0xa9 &&
                     bytes[1] == 0x14 && bytes[22] == 0x87)
            {
                prefix = ScriptPrefix;
                offset = 2;
            }
            else throw new FormatException("Expected a legacy P2PKH or P2SH script.");

            byte[] payload = new byte[21];
            payload[0] = prefix;
            Array.Copy(bytes, offset, payload, 1, 20);
            return Encoders.Base58Check.EncodeData(payload);
        }

        public static Script DecodeAddress(string address)
        {
            if (address == null) throw new ArgumentNullException(nameof(address));
            byte[] payload = Encoders.Base58Check.DecodeData(address);
            if (payload.Length != 21 || Encoders.Base58Check.EncodeData(payload) != address)
                throw new FormatException("Invalid TRI address payload.");
            if (payload[0] == PubKeyPrefix)
            {
                byte[] script = new byte[25];
                script[0] = 0x76; script[1] = 0xa9; script[2] = 0x14;
                Array.Copy(payload, 1, script, 3, 20);
                script[23] = 0x88; script[24] = 0xac;
                return new Script(script);
            }
            if (payload[0] == ScriptPrefix)
            {
                byte[] script = new byte[23];
                script[0] = 0xa9; script[1] = 0x14;
                Array.Copy(payload, 1, script, 2, 20);
                script[22] = 0x87;
                return new Script(script);
            }
            throw new FormatException("Invalid TRI mainnet prefix.");
        }

        public static long AmountToAtomicUnits(decimal amount)
        {
            if (amount < 0 || amount > MaxAtomicUnits / (decimal)UnitsPerCoin)
                throw new ArgumentOutOfRangeException(nameof(amount));
            decimal units = amount * UnitsPerCoin;
            if (units != decimal.Truncate(units))
                throw new ArgumentException("TRI supports six decimal places.", nameof(amount));
            return (long)units;
        }

        public static decimal AtomicUnitsToAmount(long units)
        {
            if (units < 0 || units > MaxAtomicUnits)
                throw new ArgumentOutOfRangeException(nameof(units));
            return units / (decimal)UnitsPerCoin;
        }
    }
}
