#if HAS_SPAN
#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using NBitcoin.Crypto;

namespace NBitcoin
{
	public static class HashcoverPSBT
	{
		private const byte Path = 1;
		private const byte Schnorr = 2;
		private const byte Shrincs = 3;
		private const byte P521 = 4;
		private const byte FormatVersion = 1;
		private static ReadOnlySpan<byte> Identifier => "NBitcoin/Hashcover"u8;
		private static readonly byte[] Prefix = [0xfc, (byte)Identifier.Length, .. Identifier];

		public static void AddHashcoverPath(this PSBTInput input, HashcoverSpendPath path)
		{
			CheckPath(input, path);
			StorePath(input, path);
		}

		public static IReadOnlyList<HashcoverSpendPath> GetHashcoverPaths(this PSBTInput input)
		{
			if (input is null)
				throw new ArgumentNullException(nameof(input));
			var paths = new List<HashcoverSpendPath>();
			foreach (var pair in input.Unknown)
			{
				if (!IsKey(pair.Key, Path))
					continue;
				if (pair.Key.Length != Prefix.Length + 34 || !pair.Key.AsSpan(Prefix.Length + 2).SequenceEqual(Hashes.SHA256(pair.Value)))
					throw new FormatException("Invalid Hashcover PSBT path key.");
				var path = DeserializePath(pair.Value);
				CheckPath(input, path);
				paths.Add(path);
			}
			return paths;
		}

		public static TaprootSignature SignHashcover(this PSBTInput input, HashcoverSpendPath path, Key key,
			TaprootSigHash? sighash = null, uint codeSeparatorPosition = uint.MaxValue)
		{
			if (key is null)
				throw new ArgumentNullException(nameof(key));
			var mode = PrepareSigning(input, path, sighash, codeSeparatorPosition, out var tx, out var precomputed);
			var signingKey = key.PubKey.TaprootInternalKey;
			var prior = input.GetHashcoverSignature(path, signingKey, codeSeparatorPosition);
			if (prior is not null)
			{
				if (prior.SigHash != mode.SigHash)
					throw new InvalidOperationException("A signature already uses another sighash type.");
				return prior;
			}
			var signature = key.SignTaprootScriptSpend(tx.GetSignatureHashTaproot(precomputed, mode), mode.SigHash);
			StorePath(input, path);
			input.Unknown[SignatureKey(Schnorr, path, signingKey.ToBytes(), codeSeparatorPosition)] = signature.ToBytes();
			return signature;
		}

		public static ShrincsTransactionSignature SignHashcover(this PSBTInput input, HashcoverSpendPath path, ShrincsPrivateKey key,
			TaprootSigHash? sighash = null, uint codeSeparatorPosition = uint.MaxValue, IShrincsState? state = null, bool randomized = false)
		{
			if (key is null)
				throw new ArgumentNullException(nameof(key));
			var mode = PrepareSigning(input, path, sighash, codeSeparatorPosition, out var tx, out var precomputed);
			var prior = input.GetHashcoverSignature(path, key.PubKey, codeSeparatorPosition);
			if (prior is not null)
			{
				if (prior.SigHash != mode.SigHash)
					throw new InvalidOperationException("A signature already uses another sighash type.");
				return prior;
			}
			var signature = ShrincsTransactionSignature.Sign(key, tx, precomputed, mode, state, randomized);
			StorePath(input, path);
			input.Unknown[SignatureKey(Shrincs, path, key.PubKey.ToBytes(), codeSeparatorPosition)] = signature.ToBytes();
			return signature;
		}

		public static P521TransactionSignature SignHashcover(this PSBTInput input, HashcoverSpendPath path, P521PrivateKey key,
			TaprootSigHash? sighash = null, uint codeSeparatorPosition = uint.MaxValue, byte[]? auxiliaryRandomness = null)
		{
			if (key is null)
				throw new ArgumentNullException(nameof(key));
			var mode = PrepareSigning(input, path, sighash, codeSeparatorPosition, out var tx, out var precomputed);
			var prior = input.GetHashcoverSignature(path, key.PubKey, codeSeparatorPosition);
			if (prior is not null)
			{
				if (prior.SigHash != mode.SigHash)
					throw new InvalidOperationException("A signature already uses another sighash type.");
				return prior;
			}
			var signature = auxiliaryRandomness is null
				? P521TransactionSignature.Sign(key, tx, precomputed, mode)
				: P521TransactionSignature.Sign(key, tx, precomputed, mode, auxiliaryRandomness);
			StorePath(input, path);
			input.Unknown[SignatureKey(P521, path, key.PubKey.ToBytes(), codeSeparatorPosition)] = signature.ToBytes();
			return signature;
		}

		public static TaprootSignature? GetHashcoverSignature(this PSBTInput input, HashcoverSpendPath path, TaprootInternalPubKey key,
			uint codeSeparatorPosition = uint.MaxValue)
		{
			if (key is null)
				throw new ArgumentNullException(nameof(key));
			CheckPath(input, path);
			if (!input.Unknown.TryGetValue(SignatureKey(Schnorr, path, key.ToBytes(), codeSeparatorPosition), out var value))
				return null;
			if (!TaprootSignature.TryParse(value, out var signature))
				throw new FormatException("Invalid Schnorr signature in a Hashcover PSBT.");
			var mode = PrepareSigning(input, path, signature.SigHash, codeSeparatorPosition, out var tx, out var precomputed);
			if (!key.AsTaprootPubKey().VerifySignature(tx.GetSignatureHashTaproot(precomputed, mode), signature.SchnorrSignature))
				throw new FormatException("Schnorr signature does not match the Hashcover PSBT.");
			return signature;
		}

		public static ShrincsTransactionSignature? GetHashcoverSignature(this PSBTInput input, HashcoverSpendPath path, ShrincsPublicKey key,
			uint codeSeparatorPosition = uint.MaxValue)
		{
			if (key is null)
				throw new ArgumentNullException(nameof(key));
			CheckPath(input, path);
			if (!input.Unknown.TryGetValue(SignatureKey(Shrincs, path, key.ToBytes(), codeSeparatorPosition), out var value))
				return null;
			if (!ShrincsTransactionSignature.TryParse(value, path.Leaf.Version, out var signature))
				throw new FormatException("Invalid SHRINCS signature in a Hashcover PSBT.");
			var mode = PrepareSigning(input, path, signature!.SigHash, codeSeparatorPosition, out var tx, out var precomputed);
			if (!signature.Verify(key, tx, precomputed, mode))
				throw new FormatException("SHRINCS signature does not match the Hashcover PSBT.");
			return signature;
		}

		public static P521TransactionSignature? GetHashcoverSignature(this PSBTInput input, HashcoverSpendPath path, P521PublicKey key,
			uint codeSeparatorPosition = uint.MaxValue)
		{
			if (key is null)
				throw new ArgumentNullException(nameof(key));
			CheckPath(input, path);
			if (!input.Unknown.TryGetValue(SignatureKey(P521, path, key.ToBytes(), codeSeparatorPosition), out var value))
				return null;
			if (!P521TransactionSignature.TryParse(value, out var signature))
				throw new FormatException("Invalid P-521 signature in a Hashcover PSBT.");
			var mode = PrepareSigning(input, path, signature!.SigHash, codeSeparatorPosition, out var tx, out var precomputed);
			if (!signature.Verify(key, tx, precomputed, mode))
				throw new FormatException("P-521 signature does not match the Hashcover PSBT.");
			return signature;
		}

		public static void FinalizeHashcover(this PSBTInput input, HashcoverSpendPath path, IEnumerable<byte[]> witnessStack,
			ScriptVerify scriptVerify = ScriptVerify.Hashcover)
		{
			CheckFlags(scriptVerify);
			CheckPath(input, path);
			var prevouts = GetPrevouts(input.PSBT);
			var tx = input.PSBT.GetGlobalTransaction();
			var witness = path.CreateWitness(witnessStack);
			if (input.IsFinalized() && (!Script.IsNullOrEmpty(input.FinalScriptSig) || witness != input.FinalScriptWitness))
				throw new InvalidOperationException("The PSBT input is already finalized with a different witness.");
			tx.Inputs[input.Index].WitScript = witness;
			var validator = tx.CreateValidator(prevouts);
			validator.ScriptVerify = scriptVerify;
			var result = validator.ValidateInput((int)input.Index, input.TaprootSighashType);
			if (result.Error is not null)
				throw new InvalidOperationException($"Hashcover witness failed script validation ({result.Error}).");
			input.FinalScriptSig = null;
			input.FinalScriptWitness = witness;
			input.ClearForFinalize();
		}

		public static Transaction ExtractHashcoverTransaction(this PSBT psbt, ScriptVerify scriptVerify = ScriptVerify.Hashcover)
		{
			if (psbt is null)
				throw new ArgumentNullException(nameof(psbt));
			CheckFlags(scriptVerify);
			var tx = psbt.ExtractTransaction();
			var validator = tx.CreateValidator(GetPrevouts(psbt));
			validator.ScriptVerify = scriptVerify;
			foreach (var input in psbt.Inputs)
			{
				var result = validator.ValidateInput((int)input.Index, input.TaprootSighashType);
				if (result.Error is not null)
					throw new InvalidOperationException($"Input {result.InputIndex} failed script validation ({result.Error}).");
			}
			return tx;
		}

		public static PSBT CombineHashcover(this PSBT target, PSBT other, ScriptVerify scriptVerify = ScriptVerify.Hashcover)
		{
			if (target is null)
				throw new ArgumentNullException(nameof(target));
			if (other is null)
				throw new ArgumentNullException(nameof(other));
			CheckFlags(scriptVerify);
			if (target.GetGlobalTransaction().GetHash() != other.GetGlobalTransaction().GetHash())
				throw new ArgumentException("Cannot combine PSBTs for different transactions.", nameof(other));
			for (int i = 0; i < target.Inputs.Count; i++)
			{
				var left = target.Inputs[i];
				var right = other.Inputs[i];
				var a = ReadPrevout(left);
				var b = ReadPrevout(right);
				if (a is not null && b is not null && (a.Value != b.Value || a.ScriptPubKey != b.ScriptPubKey))
					throw new ArgumentException($"Input {i} has conflicting prevouts.", nameof(other));
				if (left.TaprootSighashType is TaprootSigHash l && right.TaprootSighashType is TaprootSigHash r && l != r)
					throw new ArgumentException($"Input {i} has conflicting sighash types.", nameof(other));
				if (left.IsFinalized() && right.IsFinalized() &&
					((left.FinalScriptSig ?? Script.Empty) != (right.FinalScriptSig ?? Script.Empty) ||
					 (left.FinalScriptWitness ?? WitScript.Empty) != (right.FinalScriptWitness ?? WitScript.Empty)))
					throw new ArgumentException($"Input {i} has conflicting final scripts.", nameof(other));
				foreach (var pair in left.Unknown)
				{
					if (IsKnownField(pair.Key) && right.Unknown.TryGetValue(pair.Key, out var value) && !pair.Value.AsSpan().SequenceEqual(value))
						throw new ArgumentException($"Input {i} has conflicting Hashcover fields.", nameof(other));
				}
			}

			var combined = target.Clone().Combine(other);
			combined = PSBT.Load(combined.ToBytes(), target.Network);
			combined.Settings = target.Settings.Clone();
			TransactionValidator? validator = null;
			foreach (var input in combined.Inputs)
			{
				if (input.IsFinalized())
				{
					if (validator is null)
					{
						validator = combined.ForceExtractTransaction().CreateValidator(GetPrevouts(combined));
						validator.ScriptVerify = scriptVerify;
					}
					var index = (int)input.Index;
					var declared = target.Inputs[index].TaprootSighashType ?? other.Inputs[index].TaprootSighashType;
					var result = validator.ValidateInput(index, declared);
					if (result.Error is not null)
						throw new FormatException($"Invalid finalized PSBT input {input.Index} ({result.Error}).");
					ClearPartials(input);
				}
				else
				{
					ValidatePartials(input);
				}
			}
			return combined;
		}

		public static int EstimateHashcoverVirtualSize(this Transaction transaction, IReadOnlyDictionary<int, WitScript> witnesses)
		{
			if (transaction is null)
				throw new ArgumentNullException(nameof(transaction));
			if (witnesses is null)
				throw new ArgumentNullException(nameof(witnesses));
			var copy = transaction.Clone();
			foreach (var item in witnesses)
			{
				if (item.Key < 0 || item.Key >= copy.Inputs.Count)
					throw new ArgumentOutOfRangeException(nameof(witnesses), "A witness index is outside the transaction.");
				if (item.Value is null)
					throw new ArgumentException("A witness is missing.", nameof(witnesses));
				copy.Inputs[item.Key].WitScript = item.Value;
			}
			return copy.GetVirtualSize();
		}

		internal static void CheckFlags(ScriptVerify flags)
		{
			var required = ScriptVerify.Witness | ScriptVerify.Taproot | ScriptVerify.P2MR |
				ScriptVerify.DiscourageUpgradableTaprootVersion |
				ScriptVerify.DiscourageOpSuccess | ScriptVerify.DiscourageUpgradablePubKeyType |
				ScriptVerify.DiscourageUpgradableWitnessProgram;
			var scheme = flags & (ScriptVerify.CheckShrincs | ScriptVerify.TapscriptC2);
			if ((flags & required) != required || scheme == 0 ||
				(scheme.HasFlag(ScriptVerify.TapscriptC2) && (flags & (ScriptVerify.CheckShrincs | ScriptVerify.P521)) != 0))
				throw new ArgumentException("Use a Hashcover validation profile that rejects unrecognized leaves, opcodes and keys.", nameof(flags));
		}

		internal static void ClearPartials(PSBTInput input)
		{
			foreach (var key in input.Unknown.Keys.Where(IsKnownField).ToArray())
				input.Unknown.Remove(key);
		}

		private static TaprootExecutionData PrepareSigning(PSBTInput input, HashcoverSpendPath path, TaprootSigHash? sighash,
			uint codeSeparatorPosition, out Transaction tx, out TaprootReadyPrecomputedTransactionData data)
		{
			CheckPath(input, path);
			if (input.IsFinalized())
				throw new InvalidOperationException("The PSBT input is already finalized.");
			if (input.TaprootSighashType is TaprootSigHash declared && sighash is TaprootSigHash selected && selected != declared)
				throw new InvalidOperationException("The signature sighash differs from the PSBT input.");
			var mode = path.CreateExecutionData((int)input.Index, sighash ?? input.TaprootSighashType ?? TaprootSigHash.Default,
				codeSeparatorPosition);
			tx = input.PSBT.GetGlobalTransaction();
			data = tx.PrecomputeTransactionData(GetPrevouts(input.PSBT));
			return mode;
		}

		private static void CheckPath(PSBTInput input, HashcoverSpendPath path)
		{
			if (input is null)
				throw new ArgumentNullException(nameof(input));
			if (path is null)
				throw new ArgumentNullException(nameof(path));
			if (ReadPrevout(input) is not TxOut output || !path.VerifyCommitment(output.ScriptPubKey))
				throw new InvalidOperationException("The Hashcover script path does not match the previous output.");
		}

		private static TxOut? ReadPrevout(PSBTInput input)
		{
			var output = input.GetTxOut();
			if (input.NonWitnessUtxo is Transaction parent &&
				(parent.GetHash() != input.PrevOut.Hash || output is null ||
					(input.WitnessUtxo is TxOut witness && (witness.Value != output.Value || witness.ScriptPubKey != output.ScriptPubKey))))
				throw new InvalidOperationException($"Input {input.Index} has invalid or conflicting previous transactions.");
			if (output is not null && !input.IsValidMoney(output.Value))
				throw new InvalidOperationException($"Input {input.Index} has an invalid previous output amount.");
			return output;
		}

		private static TxOut[] GetPrevouts(PSBT psbt) => psbt.Inputs.Select(input =>
			ReadPrevout(input) ?? throw new InvalidOperationException($"Input {input.Index} is missing the previous output.")).ToArray();

		private static bool IsKey(ReadOnlySpan<byte> key, byte subtype) => key.Length >= Prefix.Length + 2 &&
			key.StartsWith(Prefix) && key[Prefix.Length] == subtype && key[Prefix.Length + 1] == FormatVersion;

		private static bool IsKnownField(byte[] key) => IsKey(key, Path) || IsKey(key, Schnorr) || IsKey(key, Shrincs) || IsKey(key, P521);

		private static void StorePath(PSBTInput input, HashcoverSpendPath path)
		{
			if (input.IsFinalized())
				throw new InvalidOperationException("The PSBT input is already finalized.");
			var value = SerializePath(path);
			byte[] key = [.. Prefix, Path, FormatVersion, .. Hashes.SHA256(value)];
			if (input.Unknown.TryGetValue(key, out var stored) && !stored.AsSpan().SequenceEqual(value))
				throw new FormatException("Conflicting Hashcover PSBT path data.");
			input.Unknown[key] = value;
		}

		private static byte[] SignatureKey(byte subtype, HashcoverSpendPath path, byte[] key, uint codeSeparatorPosition)
		{
			var result = new byte[Prefix.Length + 2 + 32 + 4 + key.Length];
			var data = result.AsSpan();
			Prefix.CopyTo(data);
			data[Prefix.Length] = subtype;
			data[Prefix.Length + 1] = FormatVersion;
			var tail = data.Slice(Prefix.Length + 2);
			Hashes.SHA256(SerializePath(path)).CopyTo(tail);
			BinaryPrimitives.WriteUInt32LittleEndian(tail.Slice(32), codeSeparatorPosition);
			key.CopyTo(tail.Slice(36));
			return result;
		}

		private static byte[] SerializePath(HashcoverSpendPath path)
		{
			var control = path.ControlBlockBytes;
			var script = path.Leaf.Script.ToBytes();
			var annex = path.Annex ?? Array.Empty<byte>();
			var result = new byte[checked(9 + control.Length + script.Length + annex.Length)];
			result[0] = path.IsP2MR ? (byte)2 : (byte)1;
			BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(1), control.Length);
			BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(5), script.Length);
			control.CopyTo(result, 9);
			script.CopyTo(result, 9 + control.Length);
			annex.CopyTo(result, 9 + control.Length + script.Length);
			return result;
		}

		private static HashcoverSpendPath DeserializePath(ReadOnlySpan<byte> value)
		{
			if (value.Length < 10 || value[0] is not (1 or 2))
				throw new FormatException("Invalid Hashcover PSBT path.");
			int controlSize = BinaryPrimitives.ReadInt32LittleEndian(value.Slice(1, 4));
			int scriptSize = BinaryPrimitives.ReadInt32LittleEndian(value.Slice(5, 4));
			var data = value.Slice(9);
			if (controlSize <= 0 || controlSize > 4129 || controlSize > data.Length || scriptSize < 0 || scriptSize > data.Length - controlSize)
				throw new FormatException("Invalid Hashcover PSBT path lengths.");
			var control = data.Slice(0, controlSize);
			var annexBytes = data.Slice(controlSize + scriptSize);
			if (!annexBytes.IsEmpty && annexBytes[0] != 0x50)
				throw new FormatException("Invalid Hashcover PSBT annex.");
			var annex = annexBytes.IsEmpty ? null : annexBytes.ToArray();
			var leaf = new TapScript(new Script(data.Slice(controlSize, scriptSize).ToArray()), (TapLeafVersion)(control[0] & 0xfe));
			if (value[0] == 1)
				return HashcoverSpendPath.FromTaproot(leaf, ControlBlock.FromSlice(control), annex);
			if (P2MRControlBlock.TryParse(control, out var proof))
				return HashcoverSpendPath.FromP2MR(leaf, proof!, annex);
			throw new FormatException("Invalid P2MR PSBT control block.");
		}

		private static void ValidatePartials(PSBTInput input)
		{
			var paths = new Dictionary<uint256, HashcoverSpendPath>();
			foreach (var path in input.GetHashcoverPaths())
				paths.Add(new uint256(Hashes.SHA256(SerializePath(path))), path);
			foreach (var field in input.Unknown)
			{
				bool schnorr = IsKey(field.Key, Schnorr);
				bool shrincs = IsKey(field.Key, Shrincs);
				bool p521 = IsKey(field.Key, P521);
				if (!schnorr && !shrincs && !p521)
					continue;
				var data = field.Key.AsSpan(Prefix.Length + 2);
				int keySize = schnorr ? 32 : shrincs ? ShrincsPublicKey.Size : P521PublicKey.Size;
				if (data.Length != 36 + keySize ||
					!paths.TryGetValue(new uint256(data.Slice(0, 32)), out var path))
					throw new FormatException("A Hashcover PSBT signature has an unknown script path or an invalid key.");
				uint position = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(32, 4));
				if (schnorr)
				{
					if (!TaprootInternalPubKey.TryCreate(data.Slice(36), out var key))
						throw new FormatException("Invalid Hashcover PSBT Schnorr public key.");
					input.GetHashcoverSignature(path, key, position);
				}
				else if (shrincs)
					input.GetHashcoverSignature(path, new ShrincsPublicKey(data.Slice(36).ToArray()), position);
				else
				{
					if (!P521PublicKey.TryCreate(data.Slice(36), out var key))
						throw new FormatException("Invalid Hashcover PSBT P-521 public key.");
					input.GetHashcoverSignature(path, key, position);
				}
			}
		}
	}
}
#endif
