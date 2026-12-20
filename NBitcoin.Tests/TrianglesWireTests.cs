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
