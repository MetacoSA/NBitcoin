#if HAS_SPAN
#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using NBitcoin.Crypto;
using Xunit;

namespace NBitcoin.Tests
{
	[Trait("UnitTest", "UnitTest")]
	public class ShrincsTests
	{
		private static readonly byte[] Message = { 1, 2, 3 };

		[Fact]
		public void DefaultsTo256LeavesForEitherTreeShape()
		{
			using var unbalanced = ShrincsPrivateKey.FromSeed(new byte[48]);
			using var balanced = ShrincsPrivateKey.Generate(ShrincsTreeShape.Balanced);
			Assert.Equal(256, unbalanced.LeafCount);
			Assert.Equal(256, balanced.LeafCount);
		}

		[Theory]
		[InlineData(ShrincsTreeShape.Unbalanced, 3, 4)]
		[InlineData(ShrincsTreeShape.Balanced, 3, 8)]
		public void SignsFirstAndLastReservedLeaves(ShrincsTreeShape shape, int depth, int leafCount)
		{
			using var key = ShrincsPrivateKey.FromSeed(new byte[48], shape, depth);
			Assert.Equal(leafCount, key.LeafCount);

			var first = key.Sign(Message, state: new DelegateState((publicKey, count) =>
			{
				Assert.Equal(key.PubKey.ToBytes(), publicKey.ToBytes());
				Assert.Equal(leafCount, count);
				return 0;
			}));
			Assert.Equal(shape == ShrincsTreeShape.Balanced ? 255 - depth : 254, first[0]);
			Assert.True(key.PubKey.Verify(Message, first));
			Assert.Throws<InvalidOperationException>(() => key.Sign(Message, state: Reserve(0)));

			var middle = key.Sign(Message, state: Reserve(1));
			Assert.True(key.PubKey.Verify(Message, middle));
			Assert.Throws<InvalidOperationException>(() => key.Sign(Message, state: Reserve(0)));

			var last = key.Sign(Message, state: Reserve(leafCount - 1));
			Assert.Equal(255 - depth, last[0]);
			Assert.NotEqual(first, last);
			Assert.True(key.PubKey.Verify(Message, last));

			var fallback = key.Sign(Message, state: new DelegateState((_, _) =>
				throw new InvalidOperationException("Exhausted keys must bypass state")));
			Assert.Equal(255, fallback[0]);
			Assert.True(key.PubKey.Verify(Message, fallback));
		}

		[Fact]
		public void UsesStatelessFallbackAndBindsContextAndRandomness()
		{
			using var key = ShrincsPrivateKey.FromSeed(new byte[48], depth: 1);
			var context = new byte[255];
			var deterministic = key.Sign(Message, context);
			Assert.Equal(255, deterministic[0]);
			Assert.True(key.PubKey.Verify(Message, deterministic, context));
			Assert.False(key.PubKey.Verify(Message, deterministic));
			Assert.False(key.PubKey.Verify(Message, deterministic, new byte[256]));
			Assert.Equal(deterministic, key.Sign(Message, context, state: Reserve(null)));
			Assert.Equal(deterministic, key.Sign(Message, context, state: Reserve(key.LeafCount)));

			var randomness = new byte[16];
			randomness[0] = 1;
			var hedged = key.Sign(Message, context, randomness);
			Assert.NotEqual(deterministic, hedged);
			Assert.True(key.PubKey.Verify(Message, hedged, context));
		}

		[Theory]
		[InlineData((ShrincsTreeShape)2, 1)]
		[InlineData(ShrincsTreeShape.Unbalanced, -1)]
		[InlineData(ShrincsTreeShape.Unbalanced, 0)]
		[InlineData(ShrincsTreeShape.Unbalanced, 256)]
		[InlineData(ShrincsTreeShape.Balanced, -1)]
		[InlineData(ShrincsTreeShape.Balanced, 0)]
		[InlineData(ShrincsTreeShape.Balanced, 17)]
		public void RejectsUnsupportedTreeStructures(ShrincsTreeShape shape, int depth)
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => ShrincsPrivateKey.FromSeed(new byte[48], shape, depth));
		}

		[Fact]
		public void ImportsAndExportsIndependentKeyBytes()
		{
			var seed = new byte[48];
			using var generated = ShrincsPrivateKey.FromSeed(seed, depth: 1);
			var serialized = generated.ToBytes();
			seed[0] = 1;
			Assert.Equal(serialized, generated.ToBytes());

			using var imported = ShrincsPrivateKey.Import(serialized);
			var publicBytes = generated.PubKey.ToBytes();
			Assert.True(ShrincsPublicKey.TryCreate(publicBytes, out var publicKey));
			Assert.Equal(publicBytes, imported.PubKey.ToBytes());
			Assert.Equal(generated.PubKey, imported.PubKey);
			Assert.Equal(generated.PubKey.GetHashCode(), imported.PubKey.GetHashCode());
			Assert.Equal(serialized, imported.ToBytes());

			serialized[0] ^= 1;
			Assert.NotEqual(serialized, imported.ToBytes());
			publicBytes[0] ^= 1;
			Assert.NotEqual(publicBytes, publicKey!.ToBytes());
			var exported = publicKey.ToBytes();
			exported[0] ^= 1;
			Assert.Equal(publicBytes, exported);
			Assert.NotEqual(exported, publicKey.ToBytes());
			Assert.NotEqual(publicKey, new ShrincsPublicKey(exported));

			var corruptRoot = generated.ToBytes();
			corruptRoot[48] ^= 1;
			Assert.Throws<ArgumentException>(() => ShrincsPrivateKey.Import(corruptRoot));
			corruptRoot = generated.ToBytes();
			corruptRoot[66] ^= 1;
			Assert.Throws<ArgumentException>(() => ShrincsPrivateKey.Import(corruptRoot));
			var invalidStructure = generated.ToBytes();
			invalidStructure[64] = 2;
			Assert.Throws<ArgumentException>(() => ShrincsPrivateKey.Import(invalidStructure));
			Assert.Throws<ArgumentException>(() => ShrincsPrivateKey.Import(new byte[81]));
			Assert.Throws<ArgumentException>(() => ShrincsPrivateKey.Import(new byte[83]));
			Assert.Throws<ArgumentException>(() => ShrincsPrivateKey.FromSeed(new byte[47], depth: 1));
			Assert.False(ShrincsPublicKey.TryCreate(new byte[47], out var malformed));
			Assert.Null(malformed);
			Assert.False(ShrincsPublicKey.TryCreate(new byte[49], out malformed));
			Assert.Null(malformed);
			Assert.Throws<ArgumentException>(() => new ShrincsPublicKey(new byte[47]));
		}

		[Fact]
		public void ValidatesInputsBeforeCallingStateAndPropagatesReservationFailure()
		{
			using var key = ShrincsPrivateKey.FromSeed(new byte[48], depth: 2);
			int reservations = 0;
			var failure = new InvalidOperationException("Failed to persist reservation");
			var state = new DelegateState((_, _) =>
			{
				if (reservations++ == 0)
					throw failure;
				return reservations - 1;
			});

			Assert.Throws<ArgumentException>(() => key.Sign(Message, new byte[256], state: state));
			Assert.Throws<ArgumentException>(() => key.Sign(Message, randomness: new byte[15], state: state));
			Assert.Equal(0, reservations);
			Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => key.Sign(Message, state: state)));
			Assert.Throws<InvalidOperationException>(() => key.Sign(Message, state: Reserve(-1)));
			Assert.True(key.PubKey.Verify(Message, key.Sign(Message, state: state)));
			Assert.Equal(2, reservations);
		}

		[Fact]
		public void DetectsReentrantSigningAndDisposedKeys()
		{
			using var key = ShrincsPrivateKey.FromSeed(new byte[48], depth: 1);
			var state = new DelegateState((_, _) =>
			{
				Assert.Throws<InvalidOperationException>(() => key.Sign(Message));
				Assert.Throws<InvalidOperationException>(() => key.Dispose());
				Assert.Throws<InvalidOperationException>(() => key.ToBytes());
				return 0;
			});
			var signature = key.Sign(Message, state: state);
			var publicKey = key.PubKey;

			key.Dispose();
			key.Dispose();
			Assert.Throws<ObjectDisposedException>(() => key.Sign(Message, state: state));
			Assert.Throws<ObjectDisposedException>(() => key.ToBytes());
			Assert.True(publicKey.Verify(Message, signature));
		}

		[Fact]
		public async Task DoesNotSignTwiceWithOneLeafDuringConcurrentCalls()
		{
			using var key = ShrincsPrivateKey.FromSeed(new byte[48], depth: 1);
			using var releaseReservation = new ManualResetEventSlim();
			var reservationEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			var state = new DelegateState((_, _) =>
			{
				reservationEntered.SetResult(true);
				Assert.True(releaseReservation.Wait(TimeSpan.FromSeconds(10)));
				return 0;
			});

			var signing = Task.Run(() => key.Sign(Message, state: state));
			try
			{
				await reservationEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
				Assert.Throws<InvalidOperationException>(() => key.Sign(Message, state: Reserve(0)));
			}
			finally
			{
				releaseReservation.Set();
			}
			var signature = await signing;
			Assert.True(key.PubKey.Verify(Message, signature));
			Assert.Throws<InvalidOperationException>(() => key.Sign(Message, state: Reserve(0)));
		}

		private static IShrincsState Reserve(int? index) => new DelegateState((_, _) => index);

		private sealed class DelegateState : IShrincsState
		{
			private readonly Func<ShrincsPublicKey, int, int?> _reserve;

			internal DelegateState(Func<ShrincsPublicKey, int, int?> reserve)
			{
				_reserve = reserve;
			}

			public int? ReserveLeaf(ShrincsPublicKey publicKey, int leafCount) => _reserve(publicKey, leafCount);
		}
	}
}
#endif
