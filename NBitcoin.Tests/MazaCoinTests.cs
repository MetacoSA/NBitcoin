using System;
using System.Linq;
using NBitcoin.Altcoins;
using NBitcoin.DataEncoders;
using Xunit;

namespace NBitcoin.Tests
{
    [Trait("Altcoins", "Altcoins")]
    public class MazaCoinTests
    {
        // Native network parameters: Maza Core 03e8f72746757b603d9855d3130cbffcd5100430
        // src/chainparams.cpp, src/chainparamsbase.cpp, src/version.h.
        // Genesis bytes independently reconstructed from its constructor arguments.
        [Fact]
        public void MazaNetworksMatchNativeParameters()
        {
            var networks = new[] { MazaCoin.Instance.Mainnet, MazaCoin.Instance.Testnet, MazaCoin.Instance.Regtest };
            var hashes = new[] {
                "00000c7c73d8ce604178dae13f0fc6ec0be3275614366d44b1b4b5c6e238c60c",
                "000003ae7f631de18a457fa4fa078e6fa8aff38e258458f8189810de5d62cede",
                "57939ce0a96bf42965fee5956528a456d0edfb879b8bd699bcbb4786d27b979d"
            };
            var magic = new uint[] { 0xdf03b5f8, 0x01a9fe05, 0x5aa50ffa };
            var ports = new[] { 12835, 11835, 11444 };
            var rpc = new[] { 12832, 11832, 19443 };
            var halving = new[] { 950000, 950000, 150 };
            var keyPrefix = new byte[] { 50, 88, 140 };
            var scriptPrefix = new byte[] { 9, 188, 19 };
            var secretPrefix = new byte[] { 224, 239, 239 };

            Assert.Single(AltNetworkSets.GetAll().Where(n => n.CryptoCode == "MAZA"));
            for (int i = 0; i < networks.Length; i++)
            {
                var n = networks[i];
                var genesis = n.GetGenesis();
                Assert.Equal(hashes[i], genesis.GetHash().ToString());
                // Regtest's native asserted Merkle literal is stale; the actual
                // shared constructor and its asserted genesis hash agree on this root.
                Assert.Equal("62d496378e5834989dd9594cfc168dbb76f84a39bbda18286cddc7d1d1589f4f", genesis.Header.HashMerkleRoot.ToString());
                Assert.Equal(genesis.Header.HashMerkleRoot, genesis.GetMerkleRoot().Hash);
                Assert.Equal(magic[i], n.Magic);
                Assert.Equal(ports[i], n.DefaultPort);
                Assert.Equal(rpc[i], n.RPCPort);
                Assert.Equal(halving[i], n.Consensus.SubsidyHalvingInterval);
                Assert.Equal(TimeSpan.FromSeconds(120), n.Consensus.PowTargetSpacing);
                Assert.True(n.Consensus.SupportSegwit);
                Assert.False(n.Consensus.SupportTaproot);
                Assert.Equal(70015u, n.MaxP2PVersion);
                Assert.Equal(new[] { keyPrefix[i] }, n.GetVersionBytes(Base58Type.PUBKEY_ADDRESS, true));
                Assert.Equal(new[] { scriptPrefix[i] }, n.GetVersionBytes(Base58Type.SCRIPT_ADDRESS, true));
                Assert.Equal(new[] { secretPrefix[i] }, n.GetVersionBytes(Base58Type.SECRET_KEY, true));
            }
        }

        // Synthetic public payloads 00..13 and 00..1f; independently encoded
        // using native Base58Check versions and Bech32 HRPs for each network.
        [Fact]
        public void MazaAddressFixturesMatchNativeScripts()
        {
            var networks = new[] { MazaCoin.Instance.Mainnet, MazaCoin.Instance.Testnet, MazaCoin.Instance.Regtest };
            var addresses = new[] {
                new[] { "M7uBSTV2qNDHDe2tHfNMqhFkZucgRMpJQk", "4d3T51GDiyDMgsKLHTiHxZ6VmE41H6tz7M", "maza1qqqqsyqcyq5rqwzqfpg9scrgwpugpzysnmv74zq", "maza1qqqqsyqcyq5rqwzqfpg9scrgwpugpzysnzs23v9ccrydpk8qarc0skwfpv4" },
                new[] { "cQk6raoypDpaJ7LBDc2UGTbeV5QXRpZqCg", "2JeYRKScnpGAC5TGqfZLLkzpKRXArX5wuFE", "tmaza1qqqqsyqcyq5rqwzqfpg9scrgwpugpzysnrhv2g6", "tmaza1qqqqsyqcyq5rqwzqfpg9scrgwpugpzysnzs23v9ccrydpk8qarc0sf0azt7" },
                new[] { "yLKU4EJxjbv8peagVRM3UykZDJoaUUrXSn", "8eRUv6F6pmr7sCiCXf3UoopN4GdSSt6SgR", "rmaza1qqqqsyqcyq5rqwzqfpg9scrgwpugpzysna2qfyj", "rmaza1qqqqsyqcyq5rqwzqfpg9scrgwpugpzysnzs23v9ccrydpk8qarc0sgrgsma" }
            };
            var scripts = new[] {
                "76a914000102030405060708090a0b0c0d0e0f1011121388ac",
                "a914000102030405060708090a0b0c0d0e0f1011121387",
                "0014000102030405060708090a0b0c0d0e0f10111213",
                "0020000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f"
            };
            for (int i = 0; i < networks.Length; i++)
            for (int j = 0; j < scripts.Length; j++)
            {
                var parsed = BitcoinAddress.Create(addresses[i][j], networks[i]);
                Assert.Equal(scripts[j], Encoders.Hex.EncodeData(parsed.ScriptPubKey.ToBytes()));
                Assert.Throws<FormatException>(() => BitcoinAddress.Create(addresses[i][j], networks[(i + 1) % networks.Length]));
            }
        }
    }
}
