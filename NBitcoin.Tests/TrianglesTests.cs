using System;
using NBitcoin.Altcoins;
using NBitcoin.DataEncoders;
using Xunit;

namespace NBitcoin.Tests
{
    public class TrianglesTests
    {
        [Theory]
        [Trait("UnitTest", "UnitTest")]
        [InlineData("76a914e52ad667f06016fd1e318eb99fed679aacbe300f88ac", "TWrw4PfBWQkanfBfEVrAhLkhjyJaMQLNE6")]
        [InlineData("a914e52ad667f06016fd1e318eb99fed679aacbe300f87", "CdMcdNdXEjcAXd2TKyXNkhgbTJmfyo6xtP")]
        public void LegacyAddressesRoundTrip(string scriptHex, string address)
        {
            var script = new Script(Encoders.Hex.DecodeData(scriptHex));
            Assert.Equal(address, Triangles.EncodeAddress(script));
            Assert.Equal(scriptHex, Encoders.Hex.EncodeData(Triangles.DecodeAddress(address).ToBytes()));
        }

        [Fact]
        [Trait("UnitTest", "UnitTest")]
        public void PublicKeyFixture()
        {
            var pubKey = new PubKey("03a6212cad0d8dd17792309c23668ba37aceaf38bbe7e4e6f67e0f4dfeb18579a1");
            Assert.Equal("TWrw4PfBWQkanfBfEVrAhLkhjyJaMQLNE6", Triangles.GetReceivingAddress(pubKey));
            Assert.Throws<FormatException>(() => Triangles.EncodeAddress(new Script(new byte[] { 0x51 })));
        }

        [Theory]
        [Trait("UnitTest", "UnitTest")]
        [InlineData("TWrw4PfBWQkanfBfEVrAhLkhjyJaMQLNE7")]
        [InlineData("1Mtj4LHTMgdddV82eECTBC4ZqBZG65HPiu")]
        [InlineData("n2QgMPNSAi4tQbbeMoAq17GthB9xzvsaic")]
        [InlineData("2NE8x3chvX3TMvST1STUvDmQmC449RuyJjB")]
        [InlineData("71RTJ5gTrFu1rmSyhDRjXSKWd1yaohuHw")]
        [InlineData("tKTzFYUCTd4D4A1RCkV51tZm57SAzudi6bK")]
        public void InvalidAddresses(string address)
        {
            Assert.Throws<FormatException>(() => Triangles.DecodeAddress(address));
        }

        [Fact]
        [Trait("UnitTest", "UnitTest")]
        public void AmountPrecision()
        {
            Assert.Equal(1L, Triangles.AmountToAtomicUnits(0.000001m));
            Assert.Equal(1000000L, Triangles.AmountToAtomicUnits(1m));
            Assert.Equal(1234567L, Triangles.AmountToAtomicUnits(1.234567m));
            Assert.Equal(1.234567m, Triangles.AtomicUnitsToAmount(1234567L));
            Assert.Equal(2222222000000L, Triangles.AmountToAtomicUnits(2222222m));
            Assert.Throws<ArgumentException>(() => Triangles.AmountToAtomicUnits(0.0000001m));
            Assert.Throws<ArgumentOutOfRangeException>(() => Triangles.AmountToAtomicUnits(-1m));
            Assert.Throws<ArgumentOutOfRangeException>(() => Triangles.AmountToAtomicUnits(2222222.000001m));
            Assert.Throws<ArgumentOutOfRangeException>(() => Triangles.AtomicUnitsToAmount(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => Triangles.AtomicUnitsToAmount(2222222000001L));
        }
    }
}
