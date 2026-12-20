using System;
using NBitcoin.Altcoins.HashX11;
using NBitcoin.Crypto;
using NBitcoin.DataEncoders;

namespace NBitcoin.Altcoins
{
    /// <summary>
    /// Opt-in classic TRI network metadata and wire serialization.
    /// Money.Satoshi contains TRI atomic units; Money.Coins and generic Bitcoin RPC
    /// amount conversion must not be used. This is not a PoS chain validator.
    /// </summary>
    public sealed class TrianglesNetwork : NetworkSetBase
    {
        public static TrianglesNetwork Instance { get; } = new TrianglesNetwork();
        private TrianglesNetwork() { }
        public override string CryptoCode => "TRI";
        // From classic v6.2.6.8 CBlock and genesis construction in main.cpp.
        public const string GenesisHex =
            "0100000000000000000000000000000000000000000000000000000000000000000000001ed548f842bc987ad5a88911e838eec77c9aed4e56b800a7cce7c4af7372f727023cc653ffff00202b000000" + // 80-byte header
            "01" + // transaction count
            "01000000023cc65301" + // version, time, vin count
            "0000000000000000000000000000000000000000000000000000000000000000" + // 32-byte null prevout hash
            "ffffffff3604ffff001d020f272d6a756c7920313620323031342c2049276d20646568206265736874206d616e672c204920646565656420657421ffffffff0100000000000000000000000000" + // remaining transaction
            "00"; // empty block signature
        public const string GenesisHash = "7e7a6e4dd5fe895106fca912dfbacaeaf2a89e76c6a588df8ff96e0e18b96021";

        protected override NetworkBuilder CreateMainnet() => Build(false);
        protected override NetworkBuilder CreateTestnet() => Build(true);
        // The classic daemon has -testnet, not a Bitcoin-compatible -regtest.
        protected override NetworkBuilder CreateRegtest() => null;

        private static NetworkBuilder Build(bool testnet)
        {
            return new NetworkBuilder()
                .SetName(testnet ? "tri-test" : "tri-main")
                .AddAlias(testnet ? "tri-testnet" : "tri-mainnet")
                .SetConsensus(new Consensus
                {
                    ConsensusFactory = TrianglesConsensusFactory.Instance,
                    SupportSegwit = false,
                    SupportTaproot = false,
                    CoinType = Triangles.CoinType,
                    PowLimit = new Target(0x2000ffffu),
                    PowTargetTimespan = TimeSpan.FromMinutes(30),
                    PowTargetSpacing = TimeSpan.FromMinutes(testnet ? 1 : 2),
                    CoinbaseMaturity = testnet ? 10 : 7,
                    PowAllowMinDifficultyBlocks = false,
                    PowNoRetargeting = false
                })
                .SetBase58Bytes(Base58Type.PUBKEY_ADDRESS, new byte[] { (byte)(testnet ? 111 : 65) })
                .SetBase58Bytes(Base58Type.SCRIPT_ADDRESS, new byte[] { (byte)(testnet ? 196 : 28) })
                .SetBase58Bytes(Base58Type.SECRET_KEY, new byte[] { (byte)(testnet ? 239 : 193) })
                .SetBase58Bytes(Base58Type.EXT_PUBLIC_KEY, testnet ? new byte[] { 0x04, 0x35, 0x87, 0xcf } : new byte[] { 0x04, 0x88, 0xb2, 0x1e })
                .SetBase58Bytes(Base58Type.EXT_SECRET_KEY, testnet ? new byte[] { 0x04, 0x35, 0x83, 0x94 } : new byte[] { 0x04, 0x88, 0xad, 0xe4 })
                .SetBech32(Bech32Type.WITNESS_PUBKEY_ADDRESS, (Bech32Encoder)null)
                .SetBech32(Bech32Type.WITNESS_SCRIPT_ADDRESS, (Bech32Encoder)null)
                .SetBech32(Bech32Type.TAPROOT_ADDRESS, (Bech32Encoder)null)
                .SetMagic(testnet ? 0x13043e6fu : 0x05223570u)
                .SetPort(testnet ? 24111 : 24112)
                .SetRPCPort(testnet ? 19111 : 19112)
                .SetMaxP2PVersion(70206)
                .SetGenesis(GenesisHex);
        }
    }

    public sealed class TrianglesConsensusFactory : ConsensusFactory
    {
        public static TrianglesConsensusFactory Instance { get; } = new TrianglesConsensusFactory();
        private TrianglesConsensusFactory() { }
        public override Transaction CreateTransaction() => new TrianglesTransaction();
        public override BlockHeader CreateBlockHeader() => new TrianglesBlockHeader();
        public override Block CreateBlock() => new TrianglesBlock(new TrianglesBlockHeader());
    }

    public sealed class TrianglesBlockHeader : BlockHeader
    {
        // The classic source calls this Hash9, but hashblock.h specifies the X13 chain.
        // Instantiate for each call: the internal X13 hashers carry mutable state.
        protected override HashStreamBase CreateHashStream() =>
            BufferedHashStream.CreateFrom((data, offset, count) =>
            {
                var header = new byte[count];
                Array.Copy(data, offset, header, 0, count);
                return new X13().ComputeBytes(header);
            });

        public override uint256 GetPoWHash() => GetHash();
    }

    public sealed class TrianglesBlock : Block
    {
        private byte[] signature = new byte[0];
        public TrianglesBlock(TrianglesBlockHeader header) : base(header) { }
        public override ConsensusFactory GetConsensusFactory() => TrianglesConsensusFactory.Instance;
        public byte[] BlockSignature
        {
            get => (byte[])signature.Clone();
            set => signature = value == null ? throw new ArgumentNullException(nameof(value)) : (byte[])value.Clone();
        }
        public bool IsProofOfStake => Transactions.Count > 1 &&
            Transactions[1] is TrianglesTransaction tx && tx.IsCoinStake;
        public override void ReadWrite(BitcoinStream stream)
        {
            base.ReadWrite(stream);
            stream.ReadWriteAsVarString(ref signature);
        }
    }
}
