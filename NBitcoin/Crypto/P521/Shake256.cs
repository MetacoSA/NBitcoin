#if HAS_SPAN
#nullable enable
using System;
using System.Buffers.Binary;

namespace NBitcoin.Crypto
{
	internal sealed class Shake256
	{
		internal const int Rate = 136;
		private static readonly ulong[] RoundConstants =
		{
			0x0000000000000001UL, 0x0000000000008082UL, 0x800000000000808aUL, 0x8000000080008000UL,
			0x000000000000808bUL, 0x0000000080000001UL, 0x8000000080008081UL, 0x8000000000008009UL,
			0x000000000000008aUL, 0x0000000000000088UL, 0x0000000080008009UL, 0x000000008000000aUL,
			0x000000008000808bUL, 0x800000000000008bUL, 0x8000000000008089UL, 0x8000000000008003UL,
			0x8000000000008002UL, 0x8000000000000080UL, 0x000000000000800aUL, 0x800000008000000aUL,
			0x8000000080008081UL, 0x8000000000008080UL, 0x0000000080000001UL, 0x8000000080008008UL
		};
		private static readonly int[] PiLanes =
		{
			10, 7, 11, 17, 18, 3, 5, 16, 8, 21, 24, 4, 15, 23, 19, 13, 12, 2, 20, 14, 22, 9, 6, 1
		};
		private static readonly int[] RotationCounts =
		{
			1, 3, 6, 10, 15, 21, 28, 36, 45, 55, 2, 14, 27, 41, 56, 8, 25, 43, 62, 18, 39, 61, 20, 44
		};

		private readonly ulong[] _state = new ulong[25];
		private readonly byte[] _buffer = new byte[Rate];
		private readonly byte[] _squeezeBuffer = new byte[Rate];
		private int _position;
		private bool _finalized;

		internal void Absorb(ReadOnlySpan<byte> data)
		{
			if (_finalized)
				throw new InvalidOperationException("SHAKE256 absorption has ended.");
			while (!data.IsEmpty)
			{
				int take = Math.Min(Rate - _position, data.Length);
				data.Slice(0, take).CopyTo(_buffer.AsSpan(_position));
				_position += take;
				data = data.Slice(take);
				if (_position == Rate)
					AbsorbBlock();
			}
		}

		internal void AbsorbFramed(ReadOnlySpan<byte> data)
		{
			Span<byte> length = stackalloc byte[8];
			BinaryPrimitives.WriteUInt64BigEndian(length, (ulong)data.Length);
			Absorb(length);
			Absorb(data);
		}

		internal void FinalizeAbsorb()
		{
			if (_finalized)
				return;
			_buffer[_position] = 0x1f;
			_position++;
			_buffer.AsSpan(_position).Clear();
			_buffer[Rate - 1] |= 0x80;
			AbsorbBlock();
			_position = 0;
			_finalized = true;
			FillSqueezeBuffer();
		}

		internal byte[] Squeeze(int outputLength)
		{
			var result = new byte[outputLength];
			Squeeze(result);
			return result;
		}

		internal void Squeeze(Span<byte> output)
		{
			FinalizeAbsorb();
			int offset = 0;
			while (offset < output.Length)
			{
				int take = Math.Min(Rate - _position, output.Length - offset);
				_squeezeBuffer.AsSpan(_position, take).CopyTo(output.Slice(offset, take));
				_position += take;
				offset += take;
				if (_position == Rate && offset < output.Length)
				{
					Permute(_state);
					_position = 0;
					FillSqueezeBuffer();
				}
			}
		}

		private void FillSqueezeBuffer()
		{
			for (int i = 0; i < Rate / 8; i++)
				BinaryPrimitives.WriteUInt64LittleEndian(_squeezeBuffer.AsSpan(i * 8), _state[i]);
		}

		private void AbsorbBlock()
		{
			for (int i = 0; i < Rate / 8; i++)
				_state[i] ^= BinaryPrimitives.ReadUInt64LittleEndian(_buffer.AsSpan(i * 8));
			Permute(_state);
			_position = 0;
		}

		private static void Permute(ulong[] state)
		{
			Span<ulong> c = stackalloc ulong[5];
			Span<ulong> d = stackalloc ulong[5];
			for (int round = 0; round < 24; round++)
			{
				for (int x = 0; x < 5; x++)
					c[x] = state[x] ^ state[x + 5] ^ state[x + 10] ^ state[x + 15] ^ state[x + 20];
				for (int x = 0; x < 5; x++)
					d[x] = c[(x + 4) % 5] ^ RotateLeft(c[(x + 1) % 5], 1);
				for (int y = 0; y < 25; y += 5)
					for (int x = 0; x < 5; x++)
						state[y + x] ^= d[x];

				ulong current = state[1];
				for (int i = 0; i < 24; i++)
				{
					int lane = PiLanes[i];
					ulong next = state[lane];
					state[lane] = RotateLeft(current, RotationCounts[i]);
					current = next;
				}

				for (int y = 0; y < 25; y += 5)
				{
					for (int x = 0; x < 5; x++)
						c[x] = state[y + x];
					for (int x = 0; x < 5; x++)
						state[y + x] ^= (~c[(x + 1) % 5]) & c[(x + 2) % 5];
				}
				state[0] ^= RoundConstants[round];
			}
		}

		private static ulong RotateLeft(ulong value, int shift) =>
			(value << shift) | (value >> (64 - shift));
	}
}
#endif
