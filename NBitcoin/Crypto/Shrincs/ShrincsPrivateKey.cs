#if HAS_SPAN
#nullable enable
using System;
using System.Security.Cryptography;
using System.Threading;
using static NBitcoin.Crypto.ShrincsPublicKey;

namespace NBitcoin.Crypto
{
	/// <summary>Shape of the stateful FXMSS tree.</summary>
	public enum ShrincsTreeShape : byte
	{
		Unbalanced = 0,
		Balanced = 1
	}

	/// <summary>Durable, exclusive allocation of SHRINCS stateful leaves.</summary>
	public interface IShrincsState
	{
		/// <summary>
		/// Atomically and durably reserves the next unused counter for the serialized public key.
		/// Counters start at zero and must strictly increase. Return null if state is unavailable
		/// or all <paramref name="leafCount"/> leaves are exhausted.
		/// </summary>
		/// <remarks>
		/// Commit the reservation and record exhaustion when reserving the last leaf before returning
		/// to the signer. Store state in protected, rollback-resistant storage. Never roll back a
		/// reservation even if signing fails. Keep a single active signer for a key and never
		/// export, import or restore state counters.
		/// </remarks>
		int? ReserveLeaf(ShrincsPublicKey publicKey, int leafCount);
	}

	/// <summary>Experimental SHRINCS draft v0.2.0 private key. Dispose to clear its secret bytes.</summary>
	/// <remarks>
	/// A seed or serialized key backup omits signing state. Use stateless signing after restoring a
	/// key unless the current durable state is available and the signer has exclusive access to it.
	/// Reusing a reserved stateful counter can compromise the key.
	/// </remarks>
	public sealed class ShrincsPrivateKey : IDisposable
	{
		public const int SeedSize = 48;
		public const int Size = 82;
		private const int ShapeOffset = 64;
		private const int DepthOffset = 65;
		private const int StatefulRootOffset = 66;
		private const int MaxBalancedDepth = 16;

		private readonly byte[] _bytes;
		private readonly ShrincsTreeShape _shape;
		private readonly int _depth;
		private readonly ShrincsStateful _stateful;
		private int _lastReserved = -1;
		private int _busy;
		private bool _disposed;

		private ShrincsPrivateKey(ReadOnlySpan<byte> privateKey, ShrincsStateful stateful)
		{
			Span<byte> publicKey = stackalloc byte[ShrincsPublicKey.Size];
			privateKey.Slice(2 * ElementSize, 2 * ElementSize).CopyTo(publicKey);
			privateKey.Slice(StatefulRootOffset, ElementSize).CopyTo(publicKey.Slice(2 * ElementSize));
			PubKey = new ShrincsPublicKey(publicKey);
			_shape = (ShrincsTreeShape)privateKey[ShapeOffset];
			_depth = privateKey[DepthOffset];
			LeafCount = _shape == ShrincsTreeShape.Unbalanced ? _depth + 1 : 1 << _depth;
			_stateful = stateful;
			_bytes = privateKey.ToArray();
		}

		/// <summary>The public key corresponding to this key.</summary>
		public ShrincsPublicKey PubKey { get; }

		/// <summary>The maximum number of stateful signatures this key can issue.</summary>
		public int LeafCount { get; }

		/// <summary>Generates a key from a cryptographically random seed.</summary>
		/// <param name="shape">Shape of the stateful tree.</param>
		/// <param name="depth">Unbalanced depth is 1 to 255 (default 255). Balanced depth is 1 to 16 (default 8).</param>
		public static ShrincsPrivateKey Generate(ShrincsTreeShape shape = ShrincsTreeShape.Unbalanced, int? depth = null)
		{
			int treeDepth = ValidateStructure(shape, depth);
			Span<byte> seed = stackalloc byte[SeedSize];
			try
			{
				RandomNumberGenerator.Fill(seed);
				return FromSeed(seed, shape, treeDepth);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(seed);
			}
		}

		/// <summary>Derives a key from a 48-byte uniformly random secret seed.</summary>
		/// <param name="seed">Secret seed used to derive the key.</param>
		/// <param name="shape">Shape of the stateful tree.</param>
		/// <param name="depth">Unbalanced depth is 1 to 255 (default 255). Balanced depth is 1 to 16 (default 8).</param>
		public static ShrincsPrivateKey FromSeed(ReadOnlySpan<byte> seed,
			ShrincsTreeShape shape = ShrincsTreeShape.Unbalanced, int? depth = null)
		{
			if (seed.Length != SeedSize)
				throw new ArgumentException("A SHRINCS seed must have 48 bytes.", nameof(seed));
			int treeDepth = ValidateStructure(shape, depth);
			Span<byte> privateKey = stackalloc byte[Size];
			try
			{
				seed.CopyTo(privateKey);
				privateKey[ShapeOffset] = (byte)shape;
				privateKey[DepthOffset] = (byte)treeDepth;
				ShrincsStateful stateful = ComputeRoots(privateKey, shape, treeDepth);
				return new ShrincsPrivateKey(privateKey, stateful);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(privateKey);
			}
		}

		/// <summary>Imports an 82-byte private key and validates both public roots.</summary>
		/// <remarks>Import reconstructs the trees and can be expensive for large balanced depths.</remarks>
		public static ShrincsPrivateKey Import(ReadOnlySpan<byte> secretKey)
		{
			if (secretKey.Length != Size)
				throw new ArgumentException("A SHRINCS private key must have 82 bytes.", nameof(secretKey));
			Span<byte> privateKey = stackalloc byte[Size];
			try
			{
				secretKey.CopyTo(privateKey);
				var shape = (ShrincsTreeShape)privateKey[ShapeOffset];
				int depth = privateKey[DepthOffset];
				if (!IsValidStructure(shape, depth))
					throw new ArgumentException("The private key uses an unsupported FXMSS tree structure.", nameof(secretKey));

				Span<byte> serializedRoots = stackalloc byte[2 * ElementSize];
				privateKey.Slice(SeedSize, ElementSize).CopyTo(serializedRoots);
				privateKey.Slice(StatefulRootOffset, ElementSize).CopyTo(serializedRoots.Slice(ElementSize));
				ShrincsStateful stateful = ComputeRoots(privateKey, shape, depth);
				if (!CryptographicOperations.FixedTimeEquals(serializedRoots.Slice(0, ElementSize), privateKey.Slice(SeedSize, ElementSize)) ||
					!CryptographicOperations.FixedTimeEquals(serializedRoots.Slice(ElementSize), privateKey.Slice(StatefulRootOffset, ElementSize)))
					throw new ArgumentException("The private key roots do not match the derived roots.", nameof(secretKey));
				return new ShrincsPrivateKey(privateKey, stateful);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(privateKey);
			}
		}

		/// <summary>Returns a copy of the private key encoding. Keep the returned bytes secret.</summary>
		public byte[] ToBytes()
		{
			Enter();
			try
			{
				ThrowIfDisposed();
				return (byte[])_bytes.Clone();
			}
			finally
			{
				Exit();
			}
		}

		/// <summary>Signs a message using a reserved stateful counter when available.</summary>
		/// <remarks>
		/// This instance rejects counters at or below its most recent reservation. The allocator
		/// remains responsible for ensuring that reservations never repeat across instances or restarts.
		/// The caller must keep the input buffers stable until signing returns.
		/// </remarks>
		/// <param name="message">Message to sign.</param>
		/// <param name="context">Domain-separation context of at most 255 bytes.</param>
		/// <param name="randomness">Empty for deterministic stateless signing, or 16 random bytes for hedged stateless signing.</param>
		/// <param name="state">Durable leaf allocator. An absent allocator, unavailable state or exhaustion selects stateless signing.</param>
		public byte[] Sign(ReadOnlySpan<byte> message, ReadOnlySpan<byte> context = default,
			ReadOnlySpan<byte> randomness = default, IShrincsState? state = null) =>
			Sign(message, context, randomness, state, false);

		internal byte[] Sign(ReadOnlySpan<byte> message, ReadOnlySpan<byte> context, ReadOnlySpan<byte> randomness,
			IShrincsState? state, bool bip363)
		{
			if (context.Length > byte.MaxValue)
				throw new ArgumentException("A SHRINCS context may contain at most 255 bytes.", nameof(context));
			if (!randomness.IsEmpty && randomness.Length != ElementSize)
				throw new ArgumentException("SHRINCS signing randomness must be empty or contain 16 bytes.", nameof(randomness));

			Enter();
			try
			{
				ThrowIfDisposed();
				using var hash = new ShrincsHash(PubKey.Seed);
				int? counter = _lastReserved < LeafCount - 1 ? state?.ReserveLeaf(PubKey, LeafCount) : null;
				if (counter is int reserved)
				{
					if (reserved < 0 || reserved <= _lastReserved)
						throw new InvalidOperationException("The SHRINCS state allocator returned a negative or previously reserved counter.");

					// A later failure still consumes this reservation.
					_lastReserved = reserved;
					if (reserved < LeafCount)
						return SignStateful(hash, reserved, message, context, bip363);
				}

				byte[] signature = new byte[StatelessSignatureSize];
				signature[0] = RootHeight;
				Span<byte> randomizer = signature.AsSpan(1, ElementSize);
				ShrincsHash.MessageRandomizer(randomizer, _bytes.AsSpan(ElementSize, ElementSize),
					randomness.IsEmpty ? PubKey.Seed : randomness, PubKey.StatefulRoot, default, context, message);
				Span<byte> digest = stackalloc byte[32];
				hash.MessageDigest(digest, randomizer, PubKey.StatelessRoot, PubKey.StatefulRoot, default, context, message);
				ShrincsStateless.Sign(hash, _bytes.AsSpan(0, ElementSize), digest, signature.AsSpan(SignatureHeaderSize));
				return signature;
			}
			finally
			{
				Exit();
			}
		}

		private byte[] SignStateful(ShrincsHash hash, int counter, ReadOnlySpan<byte> message, ReadOnlySpan<byte> context, bool bip363)
		{
			int depth = _depth;
			ulong index = (ulong)counter;
			if (_shape == ShrincsTreeShape.Unbalanced)
			{
				depth = Math.Min(counter + 1, _depth);
				index = counter < _depth ? 1UL : 0UL;
			}

			int height = RootHeight - depth;
			int indexSize = LeafIndexSize(depth, bip363);
			int headerSize = SignatureHeaderSize + indexSize;
			byte[] signature = new byte[headerSize + StatefulBodySize(depth)];
			signature[0] = (byte)height;
			Span<byte> leaf = stackalloc byte[9];
			ShrincsHash.WriteLeaf(leaf, height, index);
			leaf.Slice(leaf.Length - indexSize).CopyTo(signature.AsSpan(SignatureHeaderSize));

			Span<byte> randomizer = signature.AsSpan(1, ElementSize);
			ShrincsHash.MessageRandomizer(randomizer, _bytes.AsSpan(ElementSize, ElementSize), PubKey.Seed,
				PubKey.StatelessRoot, leaf, context, message);
			Span<byte> digest = stackalloc byte[32];
			hash.MessageDigest(digest, randomizer, PubKey.StatefulRoot, PubKey.StatelessRoot, leaf, context, message);
			_stateful.Sign(hash, _bytes.AsSpan(0, ElementSize), height, index, digest, signature.AsSpan(headerSize));
			return signature;
		}

		private static ShrincsStateful ComputeRoots(Span<byte> privateKey, ShrincsTreeShape shape, int depth)
		{
			using var hash = new ShrincsHash(privateKey.Slice(2 * ElementSize, ElementSize));
			ReadOnlySpan<byte> skSeed = privateKey.Slice(0, ElementSize);
			ShrincsStateless.Root(hash, skSeed, privateKey.Slice(SeedSize, ElementSize));
			return new ShrincsStateful(hash, skSeed, shape, depth, privateKey.Slice(StatefulRootOffset, ElementSize));
		}

		private static bool IsValidStructure(ShrincsTreeShape shape, int depth)
		{
			return depth > 0 && (shape == ShrincsTreeShape.Unbalanced && depth <= RootHeight ||
				shape == ShrincsTreeShape.Balanced && depth <= MaxBalancedDepth);
		}

		private static int ValidateStructure(ShrincsTreeShape shape, int? depth)
		{
			if (shape != ShrincsTreeShape.Unbalanced && shape != ShrincsTreeShape.Balanced)
				throw new ArgumentOutOfRangeException(nameof(shape));
			int treeDepth = depth ?? (shape == ShrincsTreeShape.Unbalanced ? RootHeight : 8);
			if (!IsValidStructure(shape, treeDepth))
				throw new ArgumentOutOfRangeException(nameof(depth));
			return treeDepth;
		}

		private void Enter()
		{
			if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
				throw new InvalidOperationException("The SHRINCS private key is in use.");
		}

		private void Exit() => Volatile.Write(ref _busy, 0);

		private void ThrowIfDisposed()
		{
			if (_disposed)
				throw new ObjectDisposedException(nameof(ShrincsPrivateKey));
		}

		/// <summary>Clears the secret bytes. Call when the key is idle.</summary>
		public void Dispose()
		{
			Enter();
			try
			{
				CryptographicOperations.ZeroMemory(_bytes);
				_disposed = true;
			}
			finally
			{
				Exit();
			}
		}
	}
}
#endif
