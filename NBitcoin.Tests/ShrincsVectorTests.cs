#if HAS_SPAN
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using NBitcoin.Crypto;
using NBitcoin.DataEncoders;
using Xunit;

namespace NBitcoin.Tests
{
	public class ShrincsVectorTests
	{
		private static readonly string[][] KeygenVectors = ReadVectors("keygen.csv");
		private static readonly string[][] SignatureVectors = ReadVectors("signatures_valid.csv");
		private static readonly string[][] SupplementalVectors = ReadVectors("signatures_supplemental.csv");

		public static IEnumerable<object[]> KeygenRows => RowNumbers(KeygenVectors);
		public static IEnumerable<object[]> SignatureRows => RowNumbers(SignatureVectors);
		public static TheoryData<string> SupplementalNames => new TheoryData<string>
		{
			"bxmss-3",
			"uxmss-255-last",
			"stateless-randomized"
		};

		[Theory]
		[MemberData(nameof(KeygenRows))]
		[Trait("UnitTest", "UnitTest")]
		public void MatchesReferenceKeyGeneration(int row)
		{
			var vector = KeygenVectors[row];
			using var key = DeriveKey(vector[0], vector[1]);
			Assert.Equal(Decode(vector[2]), key.ToBytes());
			Assert.Equal(Decode(vector[3]), key.PubKey.ToBytes());
		}

		[Theory]
		[MemberData(nameof(SignatureRows))]
		[Trait("UnitTest", "UnitTest")]
		public void MatchesReferenceSignature(int row)
		{
			var vector = SignatureVectors[row];
			var secretKey = Decode(vector[0]);
			using var key = ShrincsPrivateKey.Import(secretKey);
			Assert.Equal(secretKey, key.ToBytes());
			Assert.Equal(Decode(vector[1]), key.PubKey.ToBytes());
			var signature = key.Sign(Decode(vector[2]), Decode(vector[3]), Decode(vector[4]), ParseState(vector[5]));
			Assert.Equal(Decode(vector[6]), signature);
		}

		[Theory]
		[MemberData(nameof(SignatureRows))]
		[Trait("UnitTest", "UnitTest")]
		public void VerifiesReferenceSignatureAndRejectsMutations(int row)
		{
			var vector = SignatureVectors[row];
			var publicKey = Decode(vector[1]);
			var key = new ShrincsPublicKey(publicKey);
			var message = Decode(vector[2]);
			var context = Decode(vector[3]);
			var signature = Decode(vector[6]);
			Assert.True(key.Verify(message, signature, context));

			Assert.False(key.Verify(FlipBit(message, 0), signature, context));
			Assert.False(key.Verify(message, signature, context.Concat(new byte[] { 0 }).ToArray()));
			Assert.False(new ShrincsPublicKey(FlipBit(publicKey, 0)).Verify(message, signature, context));
			Assert.False(new ShrincsPublicKey(FlipBit(publicKey, 16)).Verify(message, signature, context));
			Assert.False(new ShrincsPublicKey(FlipBit(publicKey, 32)).Verify(message, signature, context));
			Assert.False(key.Verify(message, FlipBit(signature, 0), context));
			Assert.False(key.Verify(message, FlipBit(signature, 1), context));
			Assert.False(key.Verify(message, FlipBit(signature, signature.Length - 1), context));
			Assert.False(key.Verify(message, Array.Empty<byte>(), context));
			Assert.False(key.Verify(message, signature.AsSpan(0, signature.Length - 1), context));
			Assert.False(key.Verify(message, signature.Concat(new byte[] { 0 }).ToArray(), context));

			const int headerSize = 1 + 16; // Indicator and randomizer.
			var depth = 255 - signature[0];
			if (depth == 0)
			{
				const int forsSize = 10 * (1 + 13) * 16;
				Assert.False(key.Verify(message, FlipBit(signature, headerSize), context));
				Assert.False(key.Verify(message, FlipBit(signature, headerSize + forsSize), context));
				return;
			}

			var grindCounterOffset = headerSize + (Math.Min(depth, 64) + 7) / 8;
			const int grindCounterSize = 2;
			Assert.False(key.Verify(message, FlipBit(signature, grindCounterOffset), context));
			Assert.False(key.Verify(message, FlipBit(signature, grindCounterOffset + grindCounterSize), context));
			if (depth < 8)
			{
				var invalidIndex = (byte[])signature.Clone();
				invalidIndex[headerSize] |= (byte)(1 << depth);
				Assert.False(key.Verify(message, invalidIndex, context));
			}
		}

		[Theory]
		[MemberData(nameof(SupplementalNames))]
		[Trait("UnitTest", "UnitTest")]
		public void MatchesSupplementalReferenceSignatureDigest(string name)
		{
			var vector = SupplementalVectors.Single(row => row[0] == name);
			using var key = DeriveKey(vector[1], vector[2]);
			var message = Decode(vector[3]);
			var context = Decode(vector[4]);
			var signature = key.Sign(message, context, Decode(vector[5]), ParseState(vector[6]));
			Assert.Equal(Decode(vector[7]), Hashes.SHA256(signature));
			Assert.True(key.PubKey.Verify(message, signature, context));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void VerifiesDepth65AndMaximumLeafIndex()
		{
			var vector = Assert.Single(ReadVectors("signatures_verify_only.csv"));
			var key = new ShrincsPublicKey(Decode(vector[0]));
			var message = Decode(vector[1]);
			var context = Decode(vector[2]);
			var prefix = Decode(vector[3]);
			var signature = new byte[prefix.Length + 65 * 16];
			prefix.CopyTo(signature, 0);
			for (int i = 0; i < 65 * 16; i++)
				signature[prefix.Length + i] = (byte)(i & 255);

			Assert.True(key.Verify(message, signature, context));
			Assert.False(key.Verify(message, FlipBit(signature, 17), context));
			Assert.False(key.Verify(message, FlipBit(signature, signature.Length - 1), context));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void RejectsWotsCChainsWithAnInvalidConstantSum()
		{
			var vector = Assert.Single(ReadVectors("signatures_invalid_wots_c.csv"));
			var key = new ShrincsPublicKey(Decode(vector[0]));
			Assert.False(key.Verify(Decode(vector[1]), Decode(vector[3]), Decode(vector[2])));
		}

		private static string[][] ReadVectors(string fileName)
		{
			var path = Path.Combine(AppContext.BaseDirectory, "data", "shrincs", fileName);
			return File.ReadLines(path).Skip(1).Select(line => line.Split(',')).ToArray();
		}

		private static IEnumerable<object[]> RowNumbers(string[][] vectors)
		{
			for (var row = 0; row < vectors.Length; row++)
				yield return new object[] { row };
		}

		private static ShrincsPrivateKey DeriveKey(string seed, string structure)
		{
			var fields = Decode(structure);
			return ShrincsPrivateKey.FromSeed(Decode(seed), (ShrincsTreeShape)fields[0], fields[1]);
		}

		private static FixedState ParseState(string counter)
		{
			return counter.Length == 0 ? null : new FixedState(int.Parse(counter, CultureInfo.InvariantCulture));
		}

		private static byte[] Decode(string value) => Encoders.Hex.DecodeData(value);

		private static byte[] FlipBit(byte[] bytes, int offset)
		{
			var modified = (byte[])bytes.Clone();
			modified[offset] ^= 1;
			return modified;
		}

		private sealed class FixedState : IShrincsState
		{
			private readonly int _counter;

			public FixedState(int counter) => _counter = counter;

			public int? ReserveLeaf(ShrincsPublicKey publicKey, int leafCount) => _counter;
		}
	}
}
#endif
