#if HAS_SPAN
using System;
using BenchmarkDotNet.Attributes;
using NBitcoin.Crypto;

namespace NBitcoin.Bench
{
	[MemoryDiagnoser]
	public class P521Bench
	{
		private static readonly byte[] SecretKey = Secret();
		private static readonly byte[] Message = new byte[32];
		private static readonly byte[] AuxiliaryRandomness = new byte[32];
		private P521PrivateKey key = null!;
		private P521PublicKey publicKey = null!;
		private byte[] signature = null!;

		[GlobalSetup]
		public void Setup()
		{
			key = P521PrivateKey.FromBytes(SecretKey);
			publicKey = key.PubKey;
			signature = key.Sign(Message, AuxiliaryRandomness);
			if (!publicKey.Verify(Message, signature))
				throw new InvalidOperationException("P-521 benchmark setup failed.");
		}

		[GlobalCleanup]
		public void Cleanup() => key.Dispose();

		[Benchmark]
		public P521PublicKey Keygen() => P521PrivateKey.FromBytes(SecretKey).PubKey;

		[Benchmark]
		public byte[] Sign() => key.Sign(Message, AuxiliaryRandomness);

		[Benchmark]
		public bool Verify() => publicKey.Verify(Message, signature);

		private static byte[] Secret()
		{
			var secret = new byte[P521PrivateKey.Size];
			secret[^1] = 3;
			return secret;
		}
	}
}
#endif
