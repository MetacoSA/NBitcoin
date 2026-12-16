#if HAS_SPAN
#nullable enable
using System;
using System.Linq;
using NBitcoin.Crypto;
using NBitcoin.DataEncoders;
using Xunit;

namespace NBitcoin.Tests
{
	[Trait("UnitTest", "UnitTest")]
	public class HashcoverSignatureTests
	{
		private static readonly byte[] HashTypes = [0, 1, 2, 3, 0x81, 0x82, 0x83];
		private static readonly uint256 AnnexHash =
			new(Encoders.Hex.DecodeData("6e3260a44ac519cecf05d7182262dd5772421affcba93bae04686ff7b29c8ac4"));

		[Theory]
		// bitcoin-hashcover/bitcoin f546324, test_framework.script.TaprootSignatureHash.
		[InlineData(0x00, "4cd2ccef1e35e97d224707f6f55da94fb443fe4ebad5d937caa257fe818a1698", "676469a533556d34dc64f8a47f43c7b9e1d61fb95a8819b4c799503da28fbb68")]
		[InlineData(0x01, "b7854cf8402f631fb7f474bc53b67d75549795b1a1e9b2dfb8380e0e3a5a9b67", "30a9aff51acabff5ec68a24c3ec2e6a48a8d5a86e593eceb5f2d793fc9defa10")]
		[InlineData(0x02, "7138c60655658bb064e15c89f4090c6cecc453f864818a1c8df08f392435a3f9", "abd9190576062465a1174d6598f3e9be75d0fd56bcac1f4befc60a6eb5116435")]
		[InlineData(0x03, "9656c33b8bf22d22123e2e92053830f5fa8244c07c081aceaf24b986dfaa0b8b", "9206526a9de6d0868dac3e25630e252591b836ed919fc7100d72efc1cd1f0856")]
		[InlineData(0x81, "912b48b62b5fe4fb3434e50bd2e8514b2d2fbe4bc534ffeda98cda34f975f2a1", "fffcda81ee715b23bd08220aebf446ce229c1b15a4b6b45cb8f10c6e13d7fb11")]
		[InlineData(0x82, "2f06e692062b5d49dcc0fb977c6bf05ed58317126e453c8e6323fbc15a845b31", "2e4af26e655eb1c614df0755fad5496bcddd9e81e0c5e9c6a650eb634d7f18d6")]
		[InlineData(0x83, "fb2662923c96ef8959e282204d78ab3d83758f67d551bd58b0645afc12d628e2", "a240efe742d5ad8d81217980c647bb59f9dfa34d760b6613abb34e976c7c4c39")]
		public void SignatureHashesMatchReference(int hashType, string shrincsHash, string schnorrHash)
		{
			var (tx, prevouts) = Fixture();
			var script = new Script([0xab, 48, .. Enumerable.Repeat((byte)0x77, 48), 0xd2]);
			var data = new TaprootExecutionData(1, new TapScript(script, TapLeafVersion.C0).LeafHash)
			{
				SigHash = (TaprootSigHash)hashType,
				AnnexHash = AnnexHash,
				CodeseparatorPosition = 0
			};

			Assert.Equal(shrincsHash, Encoders.Hex.EncodeData(ShrincsTransactionSignature.GetSignatureHash(tx, prevouts, data).ToBytes()));
			Assert.Equal(schnorrHash, Encoders.Hex.EncodeData(tx.GetSignatureHashTaproot(prevouts, data).ToBytes()));
			Assert.Equal(0, data.KeyVersion);
		}

		[Theory]
		[InlineData(255, 5777)]
		[InlineData(254, 548)]
		[InlineData(246, 677)]
		[InlineData(191, 1563)]
		[InlineData(190, 1579)]
		[InlineData(0, 4619)]
		public void ParsingUsesTheIndicatorAndRejectsNoncanonicalSighash(int indicator, int length)
		{
			var raw = new byte[length];
			raw[0] = (byte)indicator;
			foreach (var hashType in HashTypes)
			{
				byte[] encoded = hashType == 0 ? raw : [.. raw, hashType];
				Assert.True(ShrincsTransactionSignature.TryParse(encoded, out var signature));
				Assert.Equal((TaprootSigHash)hashType, signature.SigHash);
				Assert.Equal(encoded.Length, signature.Length);
				Assert.Equal(indicator == 255, signature.IsStateless);
				Assert.Equal(encoded, signature.ToBytes());
			}

			Assert.False(ShrincsTransactionSignature.TryParse(raw.AsSpan(0, length - 1), out _));
			Assert.False(ShrincsTransactionSignature.TryParse([.. raw, 1, 1], out _));
			foreach (byte invalid in new byte[] { 0, 4, 0x7f, 0x80, 0x84, 0xff })
				Assert.False(ShrincsTransactionSignature.TryParse([.. raw, invalid], out _));
		}

		[Fact]
		public void StatefulSignaturesVerifyWithTheirEncodedSighashAndAnnex()
		{
			var (tx, prevouts) = Fixture();
			using var key = ShrincsPrivateKey.FromSeed(new byte[48], ShrincsTreeShape.Balanced, depth: 3);
			var data = ExecutionData(key.PubKey);
			var state = new TestAllocator();
			foreach (byte hashType in HashTypes)
			{
				data.SigHash = (TaprootSigHash)hashType;
				var encoded = ShrincsTransactionSignature.Sign(key, tx, prevouts, data, state).ToBytes();
				var signature = ShrincsTransactionSignature.Parse(encoded);
				Assert.False(signature.IsStateless);
				Assert.Equal((TaprootSigHash)hashType, signature.SigHash);
				data.SigHash = TaprootSigHash.Default;
				Assert.True(signature.Verify(key.PubKey, tx, prevouts, data));

				data.AnnexHash = null;
				Assert.False(signature.Verify(key.PubKey, tx, prevouts, data));
				data.AnnexHash = AnnexHash;

				data.CodeseparatorPosition = uint.MaxValue;
				Assert.False(signature.Verify(key.PubKey, tx, prevouts, data));
				data.CodeseparatorPosition = 0;

				Assert.Equal(hashType == 0 ? 580 : 581, encoded.Length);
			}
			Assert.Equal(7, state.Count);
		}

		[Fact]
		public void StatelessSigningSupportsDeterministicAndRandomizedSignatures()
		{
			var (tx, prevouts) = Fixture();
			using var key = ShrincsPrivateKey.FromSeed(new byte[48], depth: 1);
			var data = ExecutionData(key.PubKey);
			var first = ShrincsTransactionSignature.Sign(key, tx, prevouts, data);
			var second = ShrincsTransactionSignature.Sign(key, tx, prevouts, data);
			var randomized = ShrincsTransactionSignature.Sign(key, tx, prevouts, data, randomized: true);
			Assert.True(first.IsStateless);
			Assert.True(randomized.IsStateless);
			Assert.Equal(5777, first.Length);
			Assert.Equal(first.ToBytes(), second.ToBytes());
			Assert.NotEqual(first.ToBytes(), randomized.ToBytes());
			Assert.True(first.Verify(key.PubKey, tx, prevouts, data));
			Assert.True(randomized.Verify(key.PubKey, tx, prevouts, data));
		}

		[Fact]
		public void RejectsInvalidExecutionContexts()
		{
			var (tx, prevouts) = Fixture();
			var keyPath = new TaprootExecutionData(1);
			Assert.Throws<ArgumentException>(() => ShrincsTransactionSignature.GetSignatureHash(tx, prevouts, keyPath));
			keyPath.KeyVersion = ShrincsTransactionSignature.KeyVersion;
			Assert.Throws<ArgumentException>(() => tx.GetSignatureHashTaproot(prevouts, keyPath));

			var data = new TaprootExecutionData(1, uint256.One);
			Assert.Throws<ArgumentException>(() => data.SigHash = (TaprootSigHash)0x100);
			Assert.Throws<ArgumentException>(() => data.SigHash = TaprootSigHash.AnyoneCanPay);

			data.SigHash = TaprootSigHash.Single;
			tx.Outputs.RemoveAt(1);
			Assert.Throws<ArgumentException>(() => ShrincsTransactionSignature.GetSignatureHash(tx, prevouts, data));

			Assert.False(ShrincsTransactionSignature.TryParse(ReadOnlySpan<byte>.Empty, out _));
			Assert.Throws<FormatException>(() => ShrincsTransactionSignature.Parse(new byte[] { 255 }));
		}

		private static (Transaction Tx, PrecomputedTransactionData Prevouts) Fixture()
		{
			var tx = Transaction.Parse(
				"020000000211111111111111111111111111111111111111111111111111111111111111110100000000feffffff" +
				"222222222222222222222222222222222222222222222222222222222222222202000000006400000002" +
				"e8030000000000001600143333333333333333333333333333333333333333d007000000000000" +
				"22512044444444444444444444444444444444444444444444444444444444444444442a000000",
				Network.RegTest);
			return (tx, tx.PrecomputeTransactionData(new TxOut[]
			{
				new(Money.Satoshis(4500), new Script([0x52, 0x20, .. Enumerable.Repeat((byte)0x55, 32)])),
				new(Money.Satoshis(5600), new Script([0x52, 0x20, .. Enumerable.Repeat((byte)0x66, 32)]))
			}));
		}

		private static TaprootExecutionData ExecutionData(ShrincsPublicKey key)
		{
			var script = new Script([0xab, 48, .. key.ToBytes(), 0xd2]);
			return new(1, new TapScript(script, TapLeafVersion.C0).LeafHash)
			{
				AnnexHash = AnnexHash,
				CodeseparatorPosition = 0
			};
		}

		private sealed class TestAllocator : IShrincsState
		{
			public int Count { get; private set; }
			public int? ReserveLeaf(ShrincsPublicKey publicKey, int leafCount) => Count++;
		}
	}
}
#endif
