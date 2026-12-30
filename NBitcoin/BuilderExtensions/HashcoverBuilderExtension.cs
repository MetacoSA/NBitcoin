#if HAS_SPAN
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using NBitcoin.Crypto;

namespace NBitcoin.BuilderExtensions
{
	internal sealed class HashcoverBuilderExtension : BuilderExtension
	{
		private sealed class Spend
		{
			public readonly HashcoverSpendPath Path;
			public readonly int MaximumWitnessSize;
			public readonly Func<PSBTInput, IEnumerable<byte[]>?> Satisfy;
			public readonly Action<PSBTInput>? Sign;
			public readonly ScriptVerify Flags;

			public Spend(HashcoverSpendPath path, int maximumWitnessSize, Func<PSBTInput, IEnumerable<byte[]>?> satisfy,
				Action<PSBTInput>? sign, ScriptVerify flags)
			{
				Path = path;
				MaximumWitnessSize = maximumWitnessSize;
				Satisfy = satisfy;
				Sign = sign;
				Flags = flags;
			}
		}

		private readonly Dictionary<OutPoint, Spend> spends = new();

		internal void Add(Coin coin, HashcoverSpendPath path, IEnumerable<int> maximumStackElementSizes,
			Func<PSBTInput, IEnumerable<byte[]>?> satisfy, Action<PSBTInput>? sign, ScriptVerify flags)
		{
			if (coin is null)
				throw new ArgumentNullException(nameof(coin));
			if (path is null)
				throw new ArgumentNullException(nameof(path));
			if (satisfy is null)
				throw new ArgumentNullException(nameof(satisfy));
			if (maximumStackElementSizes is null)
				throw new ArgumentNullException(nameof(maximumStackElementSizes));
			bool c2 = path.Leaf.Version == TapLeafVersion.C2 && (flags & ScriptVerify.TapscriptC2) != 0;
			if ((path.Leaf.Version != TapLeafVersion.C0 && !c2) || !path.VerifyCommitment(coin.ScriptPubKey))
				throw new ArgumentException("The selected tapscript path does not match the coin.", nameof(path));
			HashcoverPSBT.CheckFlags(flags);
			var sizes = maximumStackElementSizes.Take(1001).ToArray();
			if (sizes.Length > 1000 || sizes.Any(size => size < 0 || size > 4_000_000) ||
				sizes.Sum(size => (long)size) > 4_000_000)
				throw new ArgumentOutOfRangeException(nameof(maximumStackElementSizes));
			var witness = path.CreateWitness(sizes.Select(size => new byte[size]));
			spends.Add(coin.Outpoint, new Spend(path, witness.GetSerializedSize(), satisfy, sign, flags));
		}

		internal void Prepare(PSBT psbt, TransactionBuilder builder)
		{
			if (!psbt.Inputs.Any(input => spends.ContainsKey(input.PrevOut)))
				return;
			foreach (var input in psbt.Inputs)
			{
				if (builder.FindCoin(input.PrevOut) is ICoin coin)
				{
					var existing = input.GetTxOut();
					if (existing is not null && (existing.Value != coin.TxOut.Value || existing.ScriptPubKey != coin.TxOut.ScriptPubKey))
						throw new InvalidOperationException($"PSBT prevout {input.Index} conflicts with the builder coin.");
					if (existing is null && input.NonWitnessUtxo is null)
						input.WitnessUtxo = coin.TxOut;
				}
				if (!input.IsFinalized() && spends.TryGetValue(input.PrevOut, out var spend))
					input.AddHashcoverPath(spend.Path);
			}
		}

		internal bool TryGetMaximumWitnessSize(OutPoint outPoint, out int size)
		{
			if (spends.TryGetValue(outPoint, out var spend))
			{
				size = spend.MaximumWitnessSize;
				return true;
			}
			size = 0;
			return false;
		}

		public override bool Match(ICoin coin, PSBTInput input) => spends.ContainsKey(input.PrevOut);
		public override bool CanEstimateScriptSigSize(ICoin coin) => false;
		public override bool IsCompatibleKey(IPubKey publicKey, Script scriptPubKey) => false;
		public override bool CanDeduceScriptPubKey(Script scriptSig) => false;
		public override int EstimateScriptSigSize(ICoin coin) => throw new NotSupportedException();
		public override Script DeduceScriptPubKey(Script scriptSig) => throw new NotSupportedException();

		public override void Sign(InputSigningContext context, IKeyRepository keyRepository, ISigner signer)
		{
			if (!context.Input.IsFinalized())
				spends[context.Input.PrevOut].Sign?.Invoke(context.Input);
		}

		public override void Finalize(InputSigningContext context)
		{
			var spend = spends[context.Input.PrevOut];
			var stack = spend.Satisfy(context.Input)?.ToArray();
			if (stack is null)
				return;
			if (spend.Path.CreateWitness(stack).GetSerializedSize() > spend.MaximumWitnessSize)
				throw new InvalidOperationException("The Hashcover witness exceeds the registered fee estimate.");
			context.Input.FinalizeHashcover(spend.Path, stack, spend.Flags);
		}
	}
}
#endif
