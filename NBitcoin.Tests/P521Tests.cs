#if HAS_SPAN
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NBitcoin.Crypto;
using NBitcoin.DataEncoders;
using Xunit;

namespace NBitcoin.Tests
{
	[Trait("UnitTest", "UnitTest")]
	public class P521Tests
	{
		private static readonly string[][] Vectors = File.ReadLines(
				Path.Combine(AppContext.BaseDirectory, "data", "p521", "test-vectors.csv"))
			.Skip(1)
			.Select(line => line.Split(','))
			.ToArray();
		private static readonly Dictionary<string, byte[]> HdVectors = File.ReadLines(
				Path.Combine(AppContext.BaseDirectory, "data", "p521", "hd-vectors.txt"))
			.Select(line => line.Split(' ', 2))
			.ToDictionary(parts => parts[0], parts => Encoders.Hex.DecodeData(parts[1]));

		public static IEnumerable<object[]> VectorRows => Enumerable.Range(0, Vectors.Length).Select(i => new object[] { i });

		[Fact]
		public void Shake256MatchesKnownVectors()
		{
			var empty = new Shake256();
			Assert.Equal(Decode("46b9dd2b0ba88d13233b3feb743eeb243fcd52ea62b81b82b50c27646ed5762f"), empty.Squeeze(32));

			var abc = new Shake256();
			abc.Absorb(Encoding.ASCII.GetBytes("abc"));
			Assert.Equal(Decode("483366601360a8771c6863080cc4114d8db44530f8f1e1ee4f94ea37e78b5739"), abc.Squeeze(32));
		}

		[Fact]
		public void SchnorrSignatureEncodingValidatesPointsAndScalars()
		{
			byte[] signature = Decode(Vectors[0][5]);
			Assert.Equal(signature, P521SchnorrSignature.Parse(Encoders.Hex.EncodeData(signature)).ToBytes());
			Assert.False(P521SchnorrSignature.TryParse(new byte[P521SchnorrSignature.Size - 1], out _));
			Assert.False(P521SchnorrSignature.TryParse(new byte[P521SchnorrSignature.Size + 1], out _));
			byte[] reservedBit = (byte[])signature.Clone();
			reservedBit[0] |= 0x02;
			Assert.False(P521SchnorrSignature.TryParse(reservedBit, out _));
			byte[] scalarOutOfRange = (byte[])signature.Clone();
			scalarOutOfRange.AsSpan(66).Fill(0xff);
			Assert.False(P521SchnorrSignature.TryParse(scalarOutOfRange, out _));
		}

		[Theory]
		[MemberData(nameof(VectorRows))]
		public void VerifiesOfficialVectors(int row)
		{
			var vector = Vectors[row];
			bool expected = vector[6] == "TRUE";
			if (P521PublicKey.TryCreate(Decode(vector[2]), out var publicKey))
				Assert.Equal(expected, publicKey.Verify(Decode(vector[4]), Decode(vector[5])));
			else
				Assert.False(expected);
		}

		[Theory]
		[MemberData(nameof(VectorRows))]
		public void SignsOfficialVectors(int row)
		{
			var vector = Vectors[row];
			if (vector[1].Length == 0)
				return;
			using var key = P521PrivateKey.FromBytes(Decode(vector[1]));
			Assert.Equal(Decode(vector[2]), key.PubKey.ToBytes());
			Assert.Equal(Decode(vector[5]), key.Sign(Decode(vector[4]), Decode(vector[3])));
		}

		[Fact]
		public void ExtendedKeysRoundTripAndDerivePublicChildren()
		{
			byte[] seed = Enumerable.Range(0, 64).Select(i => (byte)i).ToArray();
			using var master = P521ExtKey.CreateFromSeed(seed);
			using var account = master.Derive(521 | 0x80000000u).Derive(4 | 0x80000000u);
			var parent = account.Neuter();
			using var child = account.Derive(0);
			Assert.Equal(child.PubKey, parent.Derive(0).PubKey);
			using var grandchild = child.Derive(1);
			var publicGrandchild = parent.Derive(0).Derive(1);
			Assert.Equal(grandchild.PubKey, publicGrandchild.PubKey);
			Assert.Equal(grandchild.ToBytes(), P521ExtKey.Parse(grandchild.ToBytes()).ToBytes());
			Assert.Equal(grandchild.Neuter().ToBytes(), P521ExtPubKey.Parse(publicGrandchild.ToBytes()).ToBytes());
			Assert.Throws<InvalidOperationException>(() => parent.Derive(1 | 0x80000000u));

			using var parsed = P521ExtKey.Parse(account.ToBytes());
			Assert.Equal(account.PubKey, parsed.PubKey);
			Assert.Equal(account.ToBytes(), parsed.ToBytes());
			var parsedPublic = P521ExtPubKey.Parse(parent.ToBytes());
			Assert.Equal(parent.PubKey, parsedPublic.PubKey);
			Assert.Equal(parent.ToBytes(), parsedPublic.ToBytes());

			byte[] deepestPrivateBytes = account.ToBytes();
			deepestPrivateBytes[7] = byte.MaxValue;
			using var deepestPrivate = P521ExtKey.Parse(deepestPrivateBytes);
			Assert.Throws<InvalidOperationException>(() => deepestPrivate.Derive(0));
			byte[] deepestPublicBytes = parent.ToBytes();
			deepestPublicBytes[7] = byte.MaxValue;
			var deepestPublic = P521ExtPubKey.Parse(deepestPublicBytes);
			Assert.Throws<InvalidOperationException>(() => deepestPublic.Derive(0));
		}

		[Fact]
		public void MatchesLibP521Packed66HdVectors()
		{
			byte[] seed = Enumerable.Range(0, 64).Select(i => (byte)i).ToArray();
			byte[] masterStream = P521Curve.Expand(P521Curve.HdKeySize, P521Curve.HdMasterTag, seed);
			Assert.Equal(HdVectors["hd/master.stream"], masterStream);
			Assert.Equal(HdVectors["hd/master.scalar"],
				ScalarBytes(P521Curve.ReduceScalar(masterStream.AsSpan(0, P521Curve.Size).ToArray())));

			using var master = P521ExtKey.CreateFromSeed(seed);
			Assert.Equal(HdVectors["hd/master.private"], master.ToBytes());
			var masterPublic = master.Neuter();
			Assert.Equal(HdVectors["hd/master.public"], masterPublic.ToBytes());
			Assert.Equal(HdVectors["hd/master.id"],
				P521Curve.Expand(P521Curve.HdIdSize, P521Curve.HdIdTag, master.PubKey.ToBytes()));

			using (var secret = master.ToPrivateKey())
			{
				byte[] hardenedStream = P521Curve.Expand(P521Curve.HdKeySize, P521Curve.HdHardenedTag,
					master.ChainCode, secret.ToBytes(), IndexBytes(0x80000007u));
				Assert.Equal(HdVectors["hd/hardened.stream"], hardenedStream);
				Assert.Equal(HdVectors["hd/hardened.scalar"],
					ScalarBytes(P521Curve.ReduceScalar(hardenedStream.AsSpan(0, P521Curve.Size).ToArray())));
			}
			using var hardened = master.Derive(0x80000007u);
			Assert.Equal(HdVectors["hd/hardened.private"], hardened.ToBytes());
			Assert.Equal(HdVectors["hd/hardened.public"], hardened.Neuter().ToBytes());
			Assert.Equal(HdVectors["hd/hardened.id"],
				P521Curve.Expand(P521Curve.HdIdSize, P521Curve.HdIdTag, hardened.PubKey.ToBytes()));

			byte[] normalStream = P521Curve.Expand(P521Curve.HdKeySize, P521Curve.HdNormalTag,
				hardened.ChainCode, hardened.PubKey.ToBytes(), IndexBytes(42));
			Assert.Equal(HdVectors["hd/normal.stream"], normalStream);
			Assert.Equal(HdVectors["hd/normal.scalar"],
				ScalarBytes(P521Curve.ReduceScalar(normalStream.AsSpan(0, P521Curve.Size).ToArray())));
			using var normal = hardened.Derive(42);
			Assert.Equal(HdVectors["hd/normal.private"], normal.ToBytes());
			Assert.Equal(HdVectors["hd/normal.public"], normal.Neuter().ToBytes());
			Assert.Equal(HdVectors["hd/normal.public"], hardened.Neuter().Derive(42).ToBytes());
			Assert.Equal(HdVectors["hd/normal.id"],
				P521Curve.Expand(P521Curve.HdIdSize, P521Curve.HdIdTag, normal.PubKey.ToBytes()));
		}

		private static byte[] IndexBytes(uint index)
		{
			var bytes = new byte[4];
			System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes, index);
			return bytes;
		}

		private static byte[] ScalarBytes(System.Numerics.BigInteger scalar) =>
			P521Curve.ToBigEndianFixed(scalar, P521Curve.Size);

		private static byte[] Decode(string value) => Encoders.Hex.DecodeData(value);
	}
}
#endif
