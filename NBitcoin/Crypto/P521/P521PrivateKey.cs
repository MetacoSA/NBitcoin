#if HAS_SPAN
#nullable enable
using System;
using System.Security.Cryptography;
using System.Threading;

namespace NBitcoin.Crypto
{
	/// <summary>Experimental P-521 packed66 Schnorr private key.</summary>
	public sealed class P521PrivateKey : IDisposable
	{
		public const int Size = P521Curve.Size;
		public const int SignatureSize = P521Curve.SignatureSize;
		private readonly byte[] _bytes;
		private int _disposed;

		private P521PrivateKey(ReadOnlySpan<byte> privateKey)
		{
			_bytes = privateKey.ToArray();
			PubKey = new P521PublicKey(P521Curve.PublicKeyFromSecret(_bytes));
		}

		public P521PublicKey PubKey { get; }

		public static P521PrivateKey Generate()
		{
			Span<byte> bytes = stackalloc byte[Size];
			while (true)
			{
				RandomNumberGenerator.Fill(bytes);
				bytes[0] &= 0x01;
				if (IsValidSecret(bytes))
					return new P521PrivateKey(bytes);
			}
		}

		public static P521PrivateKey FromBytes(ReadOnlySpan<byte> secretKey)
		{
			if (secretKey.Length != Size)
				throw new ArgumentException("A P-521 private key must have 66 bytes.", nameof(secretKey));
			if (!IsValidSecret(secretKey))
				throw new ArgumentException("The P-521 private key is outside the curve order.", nameof(secretKey));
			return new P521PrivateKey(secretKey);
		}

		public byte[] ToBytes()
		{
			ThrowIfDisposed();
			return (byte[])_bytes.Clone();
		}

		/// <summary>Signs an arbitrary-length message with optional 32-byte auxiliary randomness.</summary>
		public byte[] Sign(ReadOnlySpan<byte> message, ReadOnlySpan<byte> auxiliaryRandomness = default)
		{
			if (!auxiliaryRandomness.IsEmpty && auxiliaryRandomness.Length != 32)
				throw new ArgumentException("P-521 auxiliary randomness must be empty or contain 32 bytes.", nameof(auxiliaryRandomness));
			ThrowIfDisposed();
			byte[] aux = auxiliaryRandomness.IsEmpty ? new byte[32] : auxiliaryRandomness.ToArray();
			try
			{
				return P521Curve.Sign(message.ToArray(), _bytes, aux);
			}
			finally
			{
				if (!auxiliaryRandomness.IsEmpty)
					CryptographicOperations.ZeroMemory(aux);
			}
		}

		public void Dispose()
		{
			if (Interlocked.Exchange(ref _disposed, 1) != 0)
				return;
			CryptographicOperations.ZeroMemory(_bytes);
		}

		private void ThrowIfDisposed()
		{
			if (Volatile.Read(ref _disposed) != 0)
				throw new ObjectDisposedException(nameof(P521PrivateKey));
		}

		private static bool IsValidSecret(ReadOnlySpan<byte> secretKey)
		{
			System.Numerics.BigInteger d = P521Curve.FromBigEndian(secretKey);
			return !d.IsZero && d < P521Curve.N;
		}
	}
}
#endif
