using BenchmarkDotNet.Attributes;
using NBitcoin.Crypto;
using System;

namespace NBitcoin.Bench
{
	[MemoryDiagnoser]
	public class ShrincsBench
	{
		public enum Tree
		{
			Unbalanced4,
			Unbalanced255,
			Balanced8
		}

		[Params(Tree.Unbalanced4, Tree.Unbalanced255, Tree.Balanced8)]
		public Tree Structure { get; set; }

		// Public synthetic seed and fixed message for reproducible measurements.
		private static readonly byte[] Seed = Convert.FromHexString(
			"000102030405060708090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F202122232425262728292A2B2C2D2E2F");
		private static readonly byte[] Message = new byte[32];

		private ShrincsTreeShape shape;
		private int depth;
		private ShrincsPrivateKey key;
		private ShrincsPrivateKey statefulKey;
		private ShrincsPublicKey publicKey;
		private byte[] secretKey;
		private byte[] statefulSignature;
		private byte[] statelessSignature;
		private BenchmarkState state;

		[GlobalSetup]
		public void Setup()
		{
			(shape, depth) = Structure switch
			{
				Tree.Unbalanced4 => (ShrincsTreeShape.Unbalanced, 4),
				Tree.Unbalanced255 => (ShrincsTreeShape.Unbalanced, 255),
				Tree.Balanced8 => (ShrincsTreeShape.Balanced, 8),
				_ => throw new ArgumentOutOfRangeException(nameof(Structure))
			};

			key = ShrincsPrivateKey.FromSeed(Seed, shape, depth);
			publicKey = key.PubKey;
			secretKey = key.ToBytes();
			state = new BenchmarkState(Structure == Tree.Unbalanced4 ? 0 : key.LeafCount - 1);
			statelessSignature = key.Sign(Message);
			statefulSignature = key.Sign(Message, state: state);
			int expectedStatefulLength = Structure switch
			{
				Tree.Unbalanced4 => 548,
				Tree.Unbalanced255 => 4619,
				_ => 660
			};
			if (statelessSignature.Length != ShrincsPublicKey.StatelessSignatureSize || statefulSignature.Length != expectedStatefulLength ||
				!publicKey.Verify(Message, statefulSignature) || !publicKey.Verify(Message, statelessSignature))
				throw new InvalidOperationException("SHRINCS benchmark setup produced unexpected signatures.");
		}

		// BenchmarkDotNet runs this benchmark once per iteration. Import prepares the node cache
		// outside measurement, and each fresh key signs the same message using the same leaf.
		[IterationSetup(Target = nameof(SignStatefulCached))]
		public void SetupStatefulSigning()
		{
			statefulKey = ShrincsPrivateKey.Import(secretKey);
			state.Reset();
		}

		[IterationCleanup(Target = nameof(SignStatefulCached))]
		public void CleanupStatefulSigning() => statefulKey.Dispose();

		[GlobalCleanup]
		public void Cleanup()
		{
			key.Dispose();
			Array.Clear(secretKey);
		}

		[Benchmark]
		public ShrincsPublicKey Keygen()
		{
			using var generatedKey = ShrincsPrivateKey.FromSeed(Seed, shape, depth);
			return generatedKey.PubKey;
		}

		[Benchmark]
		public byte[] SignStatefulCached() => statefulKey.Sign(Message, state: state);

		[Benchmark]
		public byte[] SignStateless() => key.Sign(Message);

		[Benchmark]
		public bool VerifyStateful() => publicKey.Verify(Message, statefulSignature);

		[Benchmark]
		public bool VerifyStateless() => publicKey.Verify(Message, statelessSignature);

		// Test-only state. Repetition measures a fixed leaf with a single message; this state
		// has no durable storage and is unsuitable for signing with real keys.
		private sealed class BenchmarkState : IShrincsState
		{
			private readonly int counter;
			private bool reserved;

			public BenchmarkState(int counter) => this.counter = counter;

			public void Reset() => reserved = false;

			public int? ReserveLeaf(ShrincsPublicKey publicKey, int leafCount)
			{
				if (reserved || counter >= leafCount)
					throw new InvalidOperationException("The stateful benchmark leaf is unavailable.");
				reserved = true;
				return counter;
			}
		}
	}
}
