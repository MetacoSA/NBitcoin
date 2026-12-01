#if HAS_SPAN
#nullable enable
using NBitcoin.Secp256k1.Musig;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;

namespace NBitcoin.Secp256k1
{
#if SECP256K1_LIB
	public
#else
	internal
#endif
	partial class ECPubKey
	{
		/* Computes ell = SHA256(pk[0], ..., pk[np-1]) */
		static void secp256k1_musig_compute_pk_hash(Span<byte> pk_hash, ECPubKey[] pk)
		{
			using SHA256 sha = new SHA256();
			sha.InitializeTagged("KeyAgg list");
			Span<byte> ser = stackalloc byte[33];
			for (int i = 0; i < pk.Length; i++)
			{
				pk[i].WriteToSpan(true, ser, out _);
				sha.Write(ser);
			}
			sha.GetHash(pk_hash);
		}

		internal static void secp256k1_xonly_ge_serialize(Span<byte> output32, ref GE ge)
		{
			if (ge.IsInfinity)
			{
				throw new InvalidOperationException("ge should not be infinite");
			}

			ge = ge.NormalizeXVariable();
			ge.x.WriteToSpan(output32);
		}

		/* Compute KeyAgg coefficient which is constant 1 for the second pubkey and
		 * otherwise tagged_hash(ell, pk), where ell is the hash of public keys.
		 * second_pk is infinity if there is no distinct second key. Both points'
		 * coordinates are normalized, as enforced by the ECPubKey constructor. */
		static Scalar secp256k1_musig_keyaggcoef_internal(ReadOnlySpan<byte> ell, ECPubKey pk, in GE second_pk)
		{

			using SHA256 sha = new SHA256();
			Span<byte> buf = stackalloc byte[33];

			if (!second_pk.IsInfinity &&
				pk.Q.x.CompareToVariable(second_pk.x) == 0 &&
				pk.Q.y.CompareToVariable(second_pk.y) == 0)
			{
				return Scalar.One;
			}
			else
			{
				sha.InitializeTagged(MusigTag);
				sha.Write(ell.Slice(0, 32));
				pk.WriteToSpan(true, buf, out _);
				sha.Write(buf);
				sha.GetHash(buf);
				return new Scalar(buf.Slice(0, 32));
			}
		}

		internal static Scalar secp256k1_musig_keyaggcoef(MusigContext pre_session, ECPubKey pk)
		{
			return secp256k1_musig_keyaggcoef_internal(pre_session.pk_hash, pk, pre_session.second_pk);
		}

		const string MusigTag = "KeyAgg coefficient";

		/// <summary>
		/// Aggregate the public keys into a single one
		/// </summary>
		/// <param name="pubkeys">The public keys to aggregate</param>
		/// <param name="sort">If true, the pubkeys will be sorted before being aggregated</param>
		/// <returns></returns>
		public static ECPubKey MusigAggregate(ECPubKey[] pubkeys, bool sort = false)
		{
			return MusigAggregate(pubkeys, null, sort);
		}

		internal static ECPubKey MusigAggregate(ECPubKey[] pubkeys, MusigContext? preSession, bool sort)
		{
			if (pubkeys == null)
				throw new ArgumentNullException(nameof(pubkeys));
			if (pubkeys.Length is 0)
				throw new ArgumentNullException(nameof(pubkeys), "At least one pubkey should be passed");
			if (sort)
			{
				pubkeys = pubkeys.ToArray();
				Array.Sort(pubkeys);
			}
			var second_pk = GE.Infinity;
			for (int i = 1; i < pubkeys.Length; i++)
			{
				if (pubkeys[0] != pubkeys[i])
				{
					second_pk = pubkeys[i].Q;
					break;
				}
			}

			Span<byte> pk_hash = stackalloc byte[32];
			secp256k1_musig_compute_pk_hash(pk_hash, pubkeys);
			var ctx = pubkeys[0].ctx;

			var s = new Scalar[pubkeys.Length];
			var p = new GE[pubkeys.Length];

			for (int i = 0; i < pubkeys.Length; i++)
			{
				p[i] = pubkeys[i].Q;
				s[i] = secp256k1_musig_keyaggcoef_internal(pk_hash, pubkeys[i], second_pk);
			}
			var pkj = ctx.EcMultContext.MultBatch(s, p);
			if (pkj.IsInfinity)
				throw new InvalidOperationException("The aggregate public key cannot be infinity");
			var pkp = pkj.ToGroupElement().NormalizeYVariable();
			if (preSession is MusigContext)
			{
				pk_hash.CopyTo(preSession.pk_hash);
				preSession.gacc = Scalar.One;
				preSession.pk_parity = pkp.y.IsOdd;
				preSession.second_pk = second_pk;
			}
			return new ECPubKey(pkp, ctx);
		}
	}
}
#endif
