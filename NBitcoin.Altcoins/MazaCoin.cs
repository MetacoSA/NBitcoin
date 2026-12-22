using NBitcoin.DataEncoders;

namespace NBitcoin.Altcoins
{
    public class MazaCoin : NetworkSetBase
    {
        public static MazaCoin Instance { get; } = new();
        public override string CryptoCode => "MAZA";

        private MazaCoin() { }

        protected override NetworkBuilder CreateMainnet()
        {
            var builder = new NetworkBuilder();

            builder.SetName("maza-main")
                .AddAlias("maza-mainnet")
                .AddAlias("mazacoin-main")
                .SetConsensus(new Consensus
                {
                    SubsidyHalvingInterval = 950000,
                    MaxSupply = Money.Coins(2_400_000_000m), // MAX_MONEY in src/amount.h
                    SupportSegwit = true,
                    SupportTaproot = false,
                    PowTargetTimespan = System.TimeSpan.FromSeconds(8 * 60),
                    PowTargetSpacing = System.TimeSpan.FromSeconds(2 * 60),
                })
                .SetBase58Bytes(Base58Type.PUBKEY_ADDRESS, [50])
                .SetBase58Bytes(Base58Type.SCRIPT_ADDRESS, [9])
                .SetBase58Bytes(Base58Type.SECRET_KEY, [224])
                .SetBase58Bytes(Base58Type.EXT_PUBLIC_KEY, [0x04, 0x88, 0xB2, 0x1E])
                .SetBase58Bytes(Base58Type.EXT_SECRET_KEY, [0x04, 0x88, 0xAD, 0xE4])
                .SetBech32(Bech32Type.WITNESS_PUBKEY_ADDRESS, Encoders.Bech32("maza"))
                .SetBech32(Bech32Type.WITNESS_SCRIPT_ADDRESS, Encoders.Bech32("maza"))
                .SetMagic(0xDF03B5F8)
                .SetPort(12835)
                .SetRPCPort(12832)
                .SetMaxP2PVersion(70015) // Maza Core PROTOCOL_VERSION; MIN_PEER_PROTO_VERSION is 70002
                .SetGenesis("0100000000000000000000000000000000000000000000000000000000000000000000004f9f58d1d1c7dd6c2818dabb394af876bb8d16fc4c59d99d9834588e3796d4621b20e552f0ff0f1e2915a87c0101000000010000000000000000000000000000000000000000000000000000000000000000ffffffff4d04ffff001d010445466562727561727920352c20323031343a2054686520426c61636b2048696c6c7320617265206e6f7420666f722073616c65202d203138363820497320546865204c415721ffffffff010088526a74000000434104678afdb0fe5548271967f1a67130b7105cd6a828e03909a67962e0ea1f61deb649f6bc3f4cef38c4f35504e51ec112de5c384df7ba0b8d578a4c702b6bf11d5fac00000000")
                .AddDNSSeeds([
                    new DNSSeedData("node.mazacoin.org", "node.mazacoin.org"),
                    new DNSSeedData("seed.mazanode.com", "seed.mazanode.com")
                ]);

            return builder;
        }

        protected override NetworkBuilder CreateTestnet()
        {
            var builder = new NetworkBuilder()
                .SetName("maza-test")
                .AddAlias("maza-testnet")
                .AddAlias("mazacoin-testnet")
                .SetConsensus(new Consensus
                {
                    SubsidyHalvingInterval = 950000,
                    MaxSupply = Money.Coins(2_400_000_000m),
                    SupportSegwit = true,
                    SupportTaproot = false,
                    PowTargetTimespan = System.TimeSpan.FromSeconds(8 * 60),
                    PowTargetSpacing = System.TimeSpan.FromSeconds(2 * 60)
                })
                .SetBase58Bytes(Base58Type.PUBKEY_ADDRESS, [88])
                .SetBase58Bytes(Base58Type.SCRIPT_ADDRESS, [188])
                .SetBase58Bytes(Base58Type.SECRET_KEY, [239])
                .SetBase58Bytes(Base58Type.EXT_PUBLIC_KEY, [0x04, 0x35, 0x87, 0xCF])
                .SetBase58Bytes(Base58Type.EXT_SECRET_KEY, [0x04, 0x35, 0x83, 0x94])
                .SetBech32(Bech32Type.WITNESS_PUBKEY_ADDRESS, Encoders.Bech32("tmaza"))
                .SetBech32(Bech32Type.WITNESS_SCRIPT_ADDRESS, Encoders.Bech32("tmaza"))
                .SetMagic(0x01A9FE05)
                .SetPort(11835)
                .SetRPCPort(11832)
                .SetMaxP2PVersion(70015) // Maza Core PROTOCOL_VERSION; MIN_PEER_PROTO_VERSION is 70002
                .SetGenesis("0100000000000000000000000000000000000000000000000000000000000000000000004f9f58d1d1c7dd6c2818dabb394af876bb8d16fc4c59d99d9834588e3796d462651f2354f0ff0f1e3dd0ab7c0101000000010000000000000000000000000000000000000000000000000000000000000000ffffffff4d04ffff001d010445466562727561727920352c20323031343a2054686520426c61636b2048696c6c7320617265206e6f7420666f722073616c65202d203138363820497320546865204c415721ffffffff010088526a74000000434104678afdb0fe5548271967f1a67130b7105cd6a828e03909a67962e0ea1f61deb649f6bc3f4cef38c4f35504e51ec112de5c384df7ba0b8d578a4c702b6bf11d5fac00000000")
                .AddDNSSeeds([
                    new DNSSeedData("mazatest.cryptoadhd.com", "mazatest.cryptoadhd.com"),
                    new DNSSeedData("testnet.seed.mazanode.com", "testnet.seed.mazanode.com")
                ]);

            return builder;
        }

        protected override NetworkBuilder CreateRegtest()
        {
            var builder = new NetworkBuilder()
                .SetName("maza-regtest")
                .AddAlias("mazacoin-regtest")
                .SetConsensus(new Consensus
                {
                    SubsidyHalvingInterval = 150,
                    MaxSupply = Money.Coins(2_400_000_000m),
                    SupportSegwit = true,
                    SupportTaproot = false,
                    PowTargetTimespan = System.TimeSpan.FromSeconds(8 * 60),
                    PowTargetSpacing = System.TimeSpan.FromSeconds(2 * 60)
                })
                .SetBase58Bytes(Base58Type.PUBKEY_ADDRESS, [140])
                .SetBase58Bytes(Base58Type.SCRIPT_ADDRESS, [19])
                .SetBase58Bytes(Base58Type.SECRET_KEY, [239])
                .SetBase58Bytes(Base58Type.EXT_PUBLIC_KEY, [0x04, 0x35, 0x87, 0xCF])
                .SetBase58Bytes(Base58Type.EXT_SECRET_KEY, [0x04, 0x35, 0x83, 0x94])
                .SetBech32(Bech32Type.WITNESS_PUBKEY_ADDRESS, Encoders.Bech32("rmaza"))
                .SetBech32(Bech32Type.WITNESS_SCRIPT_ADDRESS, Encoders.Bech32("rmaza"))
                .SetMagic(0x5AA50FFA)
                .SetPort(11444)
                .SetRPCPort(19443)
                .SetMaxP2PVersion(70015) // Maza Core PROTOCOL_VERSION; MIN_PEER_PROTO_VERSION is 70002
                .SetGenesis("0100000000000000000000000000000000000000000000000000000000000000000000004f9f58d1d1c7dd6c2818dabb394af876bb8d16fc4c59d99d9834588e3796d4623d22e552ffff7f20040000000101000000010000000000000000000000000000000000000000000000000000000000000000ffffffff4d04ffff001d010445466562727561727920352c20323031343a2054686520426c61636b2048696c6c7320617265206e6f7420666f722073616c65202d203138363820497320546865204c415721ffffffff010088526a74000000434104678afdb0fe5548271967f1a67130b7105cd6a828e03909a67962e0ea1f61deb649f6bc3f4cef38c4f35504e51ec112de5c384df7ba0b8d578a4c702b6bf11d5fac00000000");

            return builder;
        }
    }
}
