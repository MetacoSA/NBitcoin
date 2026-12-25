using System;
using NBitcoin.Altcoins;
using NBitcoin.DataEncoders;
using Xunit;

namespace NBitcoin.Tests
{
    public class TrianglesWireTests
    {
        private const string RawTx = "0100000000f153650211111111111111111111111111111111111111111111111111111111111111110000000000feffffff22222222222222222222222222222222222222222222222222222222222222220100000000fdffffff0287d61200000000001976a914e52ad667f06016fd1e318eb99fed679aacbe300f88ac6400000000000000015100000000";
        private const string ScriptHex = "76a914e52ad667f06016fd1e318eb99fed679aacbe300f88ac";

        [Fact]
        [Trait("UnitTest", "UnitTest")]
        public void GenesisAndNetwork()
        {
            var networks = TrianglesNetwork.Instance;
            Assert.Equal("TRI", networks.CryptoCode);
            Assert.Null(networks.Regtest);
            foreach (var network in new[] { networks.Mainnet, networks.Testnet })
            {
                var genesis = Assert.IsType<TrianglesBlock>(network.GetGenesis());
                Assert.IsType<TrianglesTransaction>(genesis.Transactions[0]);
                Assert.Equal(TrianglesNetwork.GenesisHash, genesis.GetHash().ToString());
                Assert.Equal("27f77273afc4e7cca700b8564eed9a7cc7ee38e81189a8d57a98bc42f848d51e", genesis.Transactions[0].GetHash().ToString());
                Assert.True(genesis.CheckMerkleRoot());
                Assert.Equal(TrianglesNetwork.GenesisHex, Encoders.Hex.EncodeData(genesis.ToBytes()));
                Assert.Empty(genesis.BlockSignature);
                Assert.False(network.Consensus.SupportSegwit);
                Assert.False(network.Consensus.SupportTaproot);
                Assert.Null(network.GetBech32Encoder(Bech32Type.WITNESS_PUBKEY_ADDRESS, false));
            }
            Assert.Equal((uint)0x05223570, networks.Mainnet.Magic);
            Assert.Equal((uint)0x13043e6f, networks.Testnet.Magic);
            var key = new PubKey("03a6212cad0d8dd17792309c23668ba37aceaf38bbe7e4e6f67e0f4dfeb18579a1");
            Assert.Equal("TWrw4PfBWQkanfBfEVrAhLkhjyJaMQLNE6", key.GetAddress(ScriptPubKeyType.Legacy, networks.Mainnet).ToString());
        }

        [Fact]
        [Trait("UnitTest", "UnitTest")]
        public void TimestampedTransaction()
        {
            var tx = TrianglesTransaction.Parse(RawTx);
            Assert.Equal(1700000000u, tx.Time);
            Assert.Equal("80e3290b9f2485fa4b65e12752ee48a442dff12e5f4fb7a769ca632014a75edb", tx.GetHash().ToString());
            Assert.Equal(RawTx, Encoders.Hex.EncodeData(tx.ToBytes()));
            Assert.Equal(RawTx, Encoders.Hex.EncodeData(tx.Clone().ToBytes()));
            Assert.Equal(1.234567m, TrianglesTransaction.ToTri(tx.Outputs[0].Value));
            Assert.Equal(0.000100m, TrianglesTransaction.ToTri(tx.Outputs[1].Value));
            Assert.Equal(TransactionCheckResult.Success, tx.Check());
            Assert.Throws<FormatException>(() => TrianglesTransaction.Parse(RawTx + "00"));
            Assert.Equal(0.000333m, tx.FeeInTri(new[] {
                new TxOut(TrianglesTransaction.FromTri(1.2m), Script.Empty),
                new TxOut(TrianglesTransaction.FromTri(0.035m), Script.Empty)
            }));
            tx.Outputs[0].Value = Money.Satoshis(Triangles.MaxAtomicUnits + 1);
            Assert.Equal(TransactionCheckResult.OutputTooLarge, tx.Check());
            tx.Outputs[0].Value = Money.Satoshis(Triangles.MaxAtomicUnits);
            Assert.Equal(TransactionCheckResult.OutputTotalTooLarge, tx.Check());
        }

        [Theory]
        [Trait("UnitTest", "UnitTest")]
        [InlineData(1, "0ef4eda36599b62302bfaae10489bacd0937159333331ba4b068105596357045")]
        [InlineData(2, "6aed9d8edde6f47ee61ed4047e907fe06a570805b5ead4bcf391379a38381f06")]
        [InlineData(3, "2dba967cbc3450ad9835139f642ab8db63552affd1fc060e04a33cc7f58f0e32")]
        [InlineData(129, "52d2d76586139ee5f7d1627a3d63198eeeea418094a3cae4eae98a0ba52b1e96")]
        [InlineData(130, "f4858ea7e26fabffe833220057e752b24abe84505593310aa103b2b2e73c6f65")]
        [InlineData(131, "1f1fa3ec03135c944e779c14e9af97ccfa920608426ae7d13a096ae9799887e4")]
        public void LegacySignatureHash(int flags, string expected)
        {
            var tx = TrianglesTransaction.Parse(RawTx);
            var script = new Script(Encoders.Hex.DecodeData(ScriptHex));
            Assert.Equal(expected, tx.GetSignatureHash(script, 1, (SigHash)flags).ToString());
            tx.Time++;
            Assert.NotEqual(expected, tx.GetSignatureHash(script, 1, (SigHash)flags).ToString());
            Assert.Throws<NotSupportedException>(() => tx.GetSignatureHash(script, 1, (SigHash)flags, tx.Outputs[0], HashVersion.WitnessV0));
        }

        [Fact]
        [Trait("UnitTest", "UnitTest")]
        public void SignAndVerifySyntheticInput()
        {
            var tx = TrianglesTransaction.Parse(RawTx);
            using (var key = new Key())
            {
                var previous = new TxOut(TrianglesTransaction.FromTri(2m), key.PubKey.Hash.ScriptPubKey);
                var coin = new Coin(tx.Inputs[0].PrevOut, previous);
                var input = tx.Inputs.FindIndexedInput(0);
                var signature = input.Sign(key, coin);
                tx.Inputs[0].ScriptSig = PayToPubkeyHashTemplate.Instance.GenerateScriptSig(signature, key.PubKey);
                Assert.True(input.VerifyScript(coin, ScriptVerify.P2SH));
                tx.Time++;
                Assert.False(input.VerifyScript(coin, ScriptVerify.P2SH));
            }
        }

        [Fact]
        [Trait("UnitTest", "UnitTest")]
        public void PublicProofOfStakeBlockRoundTrip()
        {
            // Public Classic block 2233190, from the Blockbook integration fixture:
            // https://github.com/SamiAhmed7777/blockbook/blob/f29b6406b2e1d675c3910ad19619b1ca71d6fbd5/bchain/coins/triangles/real_chain_test.go
            // Wire-format regression only; not an assertion of stake or chain validity.
            const string rawBlock =
                "010000002edec39f466c1942eb2efd99d7814f5e7991894ccda1179a036f8946a7d81f9cb998e5061b24b1799120221a" +
                "84081d864c4c0164a9a48ea6d81f1199b0d525f4e81d216b36b6021f000000000201000000e81d216b01000000000000" +
                "0000000000000000000000000000000000000000000000000000ffffffff0403661322ffffffff010000000000000000" +
                "000000000001000000e81d216b02ddee3afa34cc5872c00d385e734b598d01aa950b3b1fd9449e670c6f5ae861160100" +
                "000048473044022004b8c21b75a4b627be285ad72cd55c7ad16fd58566091d5677299f724e14f0b502202f0c84a38f99" +
                "8854e67b60175deb094d89814b8b006ffe1eed8313dd1c7549c601ffffffff05e93fc7e1827527585bd2552b676bc73a" +
                "ee22f12bc9ab29a879769556b5ccb70100000049483045022100e8a900e5efd6dedd7bc50a09323b46b78f2bedeabfa3" +
                "5478178fd708f90a73d902201ab03e7321e29b38227a50a22d1a3cb2310500c33e9ab16b387bdaa34423d78701ffffff" +
                "ff02000000000000000000b3345b0100000000232103a813ea4a61dbc784092834810ad8f2661c0d972f0c884ce8eb73" +
                "53a284139a73ac00000000463044022064d31fe82344ba86fa5dd4f765ae209d5cd8d97a6e2338571cb0ec70bb796371" +
                "022017f86328f269339617608764bb78a63251c9e7f8213a7320b91c6fd30aeb89f0";
            var block = Assert.IsType<TrianglesBlock>(Block.Parse(rawBlock, TrianglesConsensusFactory.Instance));
            Assert.Equal(2, block.Transactions.Count);
            Assert.Equal(1797332456L, block.Header.BlockTime.ToUnixTimeSeconds());
            Assert.Equal("9c1fd8a746896f039a17a1cd4c8991795e4f81d799fd2eeb42196c469fc3de2e", block.Header.HashPrevBlock.ToString());
            Assert.Equal("f425d5b099111fd8a68ea4a964014c4c861d08841a22209179b1241b06e598b9", block.Header.HashMerkleRoot.ToString());
            Assert.True(block.CheckMerkleRoot());

            var coinbase = Assert.IsType<TrianglesTransaction>(block.Transactions[0]);
            var coinstake = Assert.IsType<TrianglesTransaction>(block.Transactions[1]);
            Assert.True(coinbase.IsCoinBase);
            Assert.False(coinbase.IsCoinStake);
            Assert.Equal(1797332456u, coinbase.Time);
            Assert.Equal(1797332456u, coinstake.Time);
            Assert.Equal("35b81ff3415046aee3e426d1e10e4a5ee1acacb46bd3d7d516911ad4b9cf3b12", coinbase.GetHash().ToString());
            Assert.Equal("6c4a2a509dc78134d3b66699690ce227cc11e6923f3cb8e3ef94646d67b77d00", coinstake.GetHash().ToString());
            Assert.True(block.IsProofOfStake);
            Assert.True(coinstake.IsCoinStake);
            Assert.Equal(0m, TrianglesTransaction.ToTri(coinstake.Outputs[0].Value));
            Assert.Equal(22.754483m, TrianglesTransaction.ToTri(coinstake.Outputs[1].Value));
            Assert.Equal("3044022064d31fe82344ba86fa5dd4f765ae209d5cd8d97a6e2338571cb0ec70bb796371022017f86328f269339617608764bb78a63251c9e7f8213a7320b91c6fd30aeb89f0",
                Encoders.Hex.EncodeData(block.BlockSignature));
            Assert.Equal(rawBlock, Encoders.Hex.EncodeData(block.ToBytes()));
        }

        [Fact]
        [Trait("UnitTest", "UnitTest")]
        public void BlockSignatureRoundTrip()
        {
            var block = (TrianglesBlock)Block.Parse(TrianglesNetwork.GenesisHex, TrianglesConsensusFactory.Instance);
            block.BlockSignature = new byte[] { 1, 2, 3 };
            var bytes = block.ToBytes();
            var roundTrip = (TrianglesBlock)Block.Load(bytes, TrianglesConsensusFactory.Instance);
            Assert.Equal(new byte[] { 1, 2, 3 }, roundTrip.BlockSignature);
            Assert.Equal(block.GetHash(), roundTrip.GetHash());
        }
    }
}
