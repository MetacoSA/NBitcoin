using System;
using Xunit;

namespace NBitcoin.Tests
{
	[Trait("UnitTest", "UnitTest")]
	public class PSBTValidationTests
	{
		const long MaxMoney = 21_000_000L * Money.COIN;

		static PSBT CreatePSBT(Key key, Script script, PSBTVersion version = PSBTVersion.PSBTv0)
		{
			var funding = Network.Main.CreateTransaction();
			funding.Inputs.Add(OutPoint.Zero);
			funding.Outputs.Add(Money.Coins(1), script);
			var spending = Network.Main.CreateTransaction();
			spending.Inputs.Add(funding, 0);
			spending.Outputs.Add(Money.Coins(0.5m), key.PubKey.Hash.ScriptPubKey);
			var psbt = PSBT.FromTransaction(spending, Network.Main, version);
			psbt.Settings.AutomaticUTXOTrimming = false;
			psbt.AddTransactions(funding);
			return psbt;
		}

		[Theory]
		[InlineData(-1L)]
		[InlineData(MaxMoney + 1)]
		public void RejectsOutOfRangeUtxos(long amount)
		{
			using var key = new Key();
			foreach (var version in new[] { PSBTVersion.PSBTv0, PSBTVersion.PSBTv2 })
			{
				var psbt = CreatePSBT(key, key.PubKey.WitHash.ScriptPubKey, version);
				var invalid = new TxOut(Money.Satoshis(amount), key.PubKey.WitHash.ScriptPubKey);
				Assert.Throws<ArgumentOutOfRangeException>(() => psbt.Inputs[0].WitnessUtxo = invalid);
				psbt.Inputs[0].NonWitnessUtxo = null;
				psbt.Inputs[0].WitnessUtxo = null;
				psbt.Inputs[0].Unknown.Add(new byte[] { PSBTConstants.PSBT_IN_WITNESS_UTXO }, invalid.ToBytes());
				Assert.Throws<FormatException>(() => PSBT.Load(psbt.ToBytes(), Network.Main));

				psbt = CreatePSBT(key, key.PubKey.WitHash.ScriptPubKey, version);
				var funding = psbt.Inputs[0].NonWitnessUtxo;
				funding.Outputs[0].Value = invalid.Value;
				psbt.Inputs[0].NonWitnessUtxo = null;
				Assert.Throws<ArgumentException>(() => psbt.Inputs[0].NonWitnessUtxo = funding);
				funding.Outputs[0].Value = Money.Coins(1);
				funding.Outputs.Add(invalid);
				psbt.Inputs[0].Unknown.Add(new byte[] { PSBTConstants.PSBT_IN_NON_WITNESS_UTXO }, funding.ToBytes());
				Assert.Throws<FormatException>(() => PSBT.Load(psbt.ToBytes(), Network.Main));
			}
		}

		[Theory]
		[InlineData(-1L)]
		[InlineData(MaxMoney + 1)]
		public void RejectsOutOfRangeV0Outputs(long amount)
		{
			using var key = new Key();
			var psbt = CreatePSBT(key, key.PubKey.WitHash.ScriptPubKey);
			Assert.Throws<ArgumentOutOfRangeException>(() => psbt.Outputs[0].Value = Money.Satoshis(amount));
			var spending = psbt.GetGlobalTransaction();
			spending.Outputs[0].Value = Money.Satoshis(amount);
			Assert.Throws<FormatException>(() => PSBT.FromTransaction(spending, Network.Main));
		}

		[Theory]
		[InlineData(-1L, false)]
		[InlineData(-1L, true)]
		[InlineData(MaxMoney + 1, false)]
		[InlineData(MaxMoney + 1, true)]
		public void MutatedUtxoCannotChangeFees(long amount, bool witnessOnly)
		{
			using var key = new Key();
			foreach (var version in new[] { PSBTVersion.PSBTv0, PSBTVersion.PSBTv2 })
			{
				var psbt = CreatePSBT(key, key.PubKey.WitHash.ScriptPubKey, version);
				if (witnessOnly)
					psbt.Inputs[0].NonWitnessUtxo = null;
				else
					psbt.Inputs[0].WitnessUtxo = null;
				Assert.Equal(Money.Coins(0.5m), psbt.GetFee());
				psbt.Inputs[0].GetTxOut().Value = Money.Satoshis(amount);
				foreach (var untrusted in new[] { false, true })
				{
					psbt.Settings.AllowUntrustedFeeCalculation = untrusted;
					Assert.False(psbt.TryGetFee(out _));
					Assert.False(psbt.TryGetEstimatedFeeRate(out _));
				}
				psbt.Inputs[0].FinalScriptWitness = WitScript.Empty;
				Assert.False(psbt.TryGetEstimatedFeeRate(out _));
			}
		}

		[Theory]
		[InlineData(-1L)]
		[InlineData(MaxMoney + 1)]
		public void MutatedV0OutputCannotChangeFees(long amount)
		{
			using var key = new Key();
			var psbt = CreatePSBT(key, key.PubKey.WitHash.ScriptPubKey);
			Assert.Equal(Money.Coins(0.5m), psbt.GetFee());
			psbt.GetGlobalTransaction(true).Outputs[0].Value = Money.Satoshis(amount);
			Assert.False(psbt.TryGetFee(out _));
		}

		[Fact]
		public void FeeCalculationOnlyUsesReferencedPreviousOutputs()
		{
			using var key = new Key();
			var psbt = CreatePSBT(key, key.PubKey.WitHash.ScriptPubKey);
			var funding = psbt.Inputs[0].NonWitnessUtxo;
			funding.Outputs.Add(Money.Coins(1), Script.Empty);
			var spending = psbt.GetGlobalTransaction();
			spending.Inputs[0].PrevOut.Hash = funding.GetHash();
			psbt = PSBT.FromTransaction(spending, Network.Main);
			psbt.Settings.AutomaticUTXOTrimming = false;
			psbt.AddTransactions(funding);
			funding.Outputs[1].Value = Money.Satoshis(-1);
			Assert.Equal(Money.Coins(0.5m), psbt.GetFee());
		}

		[Theory]
		[InlineData(0L)]
		[InlineData(MaxMoney)]
		public void AcceptsBoundaryAmounts(long amount)
		{
			using var key = new Key();
			var psbt = CreatePSBT(key, key.PubKey.WitHash.ScriptPubKey);
			psbt.Inputs[0].NonWitnessUtxo = null;
			psbt.Inputs[0].WitnessUtxo = new TxOut(Money.Satoshis(amount), key.PubKey.WitHash.ScriptPubKey);
			Assert.Equal(amount, PSBT.Load(psbt.ToBytes(), Network.Main).Inputs[0].WitnessUtxo.Value.Satoshi);
			var spending = psbt.GetGlobalTransaction();
			spending.Outputs[0].Value = Money.Satoshis(amount);
			Assert.Equal(amount, PSBT.FromTransaction(spending, Network.Main).Outputs[0].Value.Satoshi);
		}

		[Theory]
		[InlineData(PSBTVersion.PSBTv0)]
		[InlineData(PSBTVersion.PSBTv2)]
		public void SegwitV0SupportsWitnessOnlySigningAndFees(PSBTVersion version)
		{
			using var key = new Key();
			foreach (var wrapped in new[] { false, true })
			{
				var redeem = key.PubKey.WitHash.ScriptPubKey;
				var psbt = CreatePSBT(key, wrapped ? redeem.Hash.ScriptPubKey : redeem, version);
				if (wrapped)
					psbt.Inputs[0].RedeemScript = redeem;
				var funding = psbt.Inputs[0].NonWitnessUtxo;
				psbt.Inputs[0].WitnessUtxo = funding.Outputs[0];
				psbt.Inputs[0].NonWitnessUtxo = null;
				Assert.False(psbt.Inputs[0].IsNonWitnessUTXOMissing());
				Assert.Equal(Money.Coins(0.5m), psbt.GetFee());
				var builder = Network.Main.CreateTransactionBuilder().AddKeys(key);
				var builderPSBT = psbt.Clone();
				builder.SignPSBT(builderPSBT);
				Assert.NotEmpty(builderPSBT.Inputs[0].PartialSigs);
				psbt.Inputs[0].Sign(key);
				Assert.NotEmpty(psbt.Inputs[0].PartialSigs);
			}
		}

		[Theory]
		[InlineData(PSBTVersion.PSBTv0)]
		[InlineData(PSBTVersion.PSBTv2)]
		public void LegacySigningRequiresMatchingNonWitnessUtxo(PSBTVersion version)
		{
			using var key = new Key();
			var builder = Network.Main.CreateTransactionBuilder().AddKeys(key);

			var missing = CreatePSBT(key, key.PubKey.Hash.ScriptPubKey, version);
			missing.Inputs[0].WitnessUtxo = missing.Inputs[0].NonWitnessUtxo.Outputs[0];
			missing.Inputs[0].NonWitnessUtxo = null;
			Assert.True(missing.Inputs[0].IsNonWitnessUTXOMissing());
			Assert.Throws<PSBTException>(() => builder.SignPSBT(missing));
			Assert.Throws<PSBTException>(() => builder.SignPSBTInput(missing.Inputs[0]));
			Assert.Empty(missing.Inputs[0].PartialSigs);

			var matching = CreatePSBT(key, key.PubKey.Hash.ScriptPubKey, version);
			builder.SignPSBT(matching);
			Assert.NotEmpty(matching.Inputs[0].PartialSigs);

			var matchingInput = CreatePSBT(key, key.PubKey.Hash.ScriptPubKey, version);
			builder.SignPSBTInput(matchingInput.Inputs[0]);
			Assert.NotEmpty(matchingInput.Inputs[0].PartialSigs);

			var mismatched = CreatePSBT(key, key.PubKey.Hash.ScriptPubKey, version);
			var funding = mismatched.Inputs[0].NonWitnessUtxo;
			var other = Network.Main.CreateTransaction();
			other.Inputs.Add(OutPoint.Zero);
			other.Outputs.Add(funding.Outputs[0].Value, funding.Outputs[0].ScriptPubKey);
			other.Outputs.Add(Money.Coins(0.1m), Script.Empty);
			mismatched.Inputs[0].WitnessUtxo = funding.Outputs[0];
			mismatched.Inputs[0].NonWitnessUtxo = other;
			builder.SignPSBT(mismatched);
			builder.SignPSBTInput(mismatched.Inputs[0]);
			Assert.Empty(mismatched.Inputs[0].PartialSigs);

			var builderCoin = CreatePSBT(key, key.PubKey.Hash.ScriptPubKey, version);
			var builderCoinFunding = builderCoin.Inputs[0].NonWitnessUtxo;
			builderCoin.Inputs[0].WitnessUtxo = builderCoinFunding.Outputs[0];
			builderCoin.Inputs[0].NonWitnessUtxo = other;
			var builderWithCoin = Network.Main.CreateTransactionBuilder()
				.AddKeys(key)
				.AddCoins(new Coin(builderCoinFunding, 0));
			Assert.Throws<PSBTException>(() => builderWithCoin.SignPSBT(builderCoin));
			Assert.Empty(builderCoin.Inputs[0].PartialSigs);
		}

		[Theory]
		[InlineData(PSBTVersion.PSBTv0)]
		[InlineData(PSBTVersion.PSBTv2)]
		public void SegwitSigningStillWorksWithWitnessUtxoOnly(PSBTVersion version)
		{
			using var key = new Key();
			var builder = Network.Main.CreateTransactionBuilder().AddKeys(key);
			foreach (var wrapped in new[] { false, true })
			{
				var redeem = key.PubKey.WitHash.ScriptPubKey;
				var psbt = CreatePSBT(key, wrapped ? redeem.Hash.ScriptPubKey : redeem, version);
				if (wrapped)
					psbt.Inputs[0].RedeemScript = redeem;
				psbt.Inputs[0].WitnessUtxo = psbt.Inputs[0].NonWitnessUtxo.Outputs[0];
				psbt.Inputs[0].NonWitnessUtxo = null;
				Assert.False(psbt.Inputs[0].IsNonWitnessUTXOMissing());
				builder.SignPSBT(psbt);
				Assert.NotEmpty(psbt.Inputs[0].PartialSigs);
			}
		}

		[Fact]
		public void UnknownP2shRedeemCannotAuthenticateFees()
		{
			using var key = new Key();
			var psbt = CreatePSBT(key, key.PubKey.WitHash.ScriptPubKey.Hash.ScriptPubKey);
			psbt.Inputs[0].WitnessUtxo = psbt.Inputs[0].GetTxOut();
			psbt.Inputs[0].NonWitnessUtxo = null;
			Assert.True(psbt.Inputs[0].IsNonWitnessUTXOMissing());
			Assert.False(psbt.TryGetFee(out _));
		}

		[Fact]
		public void AutomaticTrimmingSupportsSegwitV0WitnessUtxo()
		{
			using var key = new Key();
			var psbt = CreatePSBT(key, key.PubKey.WitHash.ScriptPubKey);
			var funding = psbt.Inputs[0].NonWitnessUtxo;
			psbt.Settings.AutomaticUTXOTrimming = true;
			psbt.AddTransactions(funding);
			Assert.False(psbt.Inputs[0].TrySlimUTXO());
			Assert.Null(psbt.Inputs[0].NonWitnessUtxo);
			Assert.NotNull(psbt.Inputs[0].WitnessUtxo);
			Assert.True(psbt.TryGetFee(out _));
		}

		[Fact]
		public void RejectsStandaloneAnyoneCanPay()
		{
			using var key = new Key();
			var psbt = CreatePSBT(key, key.PubKey.WitHash.ScriptPubKey);
			Assert.Throws<ArgumentOutOfRangeException>(() => psbt.Inputs[0].SighashType = SigHash.AnyoneCanPay);
			Assert.Throws<ArgumentOutOfRangeException>(() => psbt.Inputs[0].TaprootSighashType = TaprootSigHash.AnyoneCanPay);
			psbt.Inputs[0].Unknown.Add(new byte[] { PSBTConstants.PSBT_IN_SIGHASH }, new byte[] { 0x80, 0, 0, 0 });
			Assert.Throws<FormatException>(() => PSBT.Load(psbt.ToBytes(), Network.Main));
			psbt = CreatePSBT(key, key.PubKey.WitHash.ScriptPubKey);
			psbt.Settings.SigningOptions.SigHash = SigHash.AnyoneCanPay;
			Assert.Throws<InvalidOperationException>(() => psbt.Inputs[0].Sign(key));
			psbt.Inputs[0].SighashType = SigHash.All | SigHash.AnyoneCanPay;
			psbt.Settings.SigningOptions.SigHash = SigHash.All | SigHash.AnyoneCanPay;
			psbt.SignWithKeys(key).Finalize();
		}

		[Theory]
		[InlineData(PSBTVersion.PSBTv0)]
		[InlineData(PSBTVersion.PSBTv2)]
		public void EnforcesEcdsaSighashDuringSigningAndFinalization(PSBTVersion version)
		{
			using var key = new Key();
			var psbt = CreatePSBT(key, key.PubKey.WitHash.ScriptPubKey, version);
			psbt.Inputs[0].SighashType = SigHash.None;
			Assert.Throws<InvalidOperationException>(() => psbt.Inputs[0].Sign(key));
			var builder = Network.Main.CreateTransactionBuilder().AddKeys(key);
			Assert.Throws<InvalidOperationException>(() => builder.SignPSBT(psbt));
			Assert.Throws<InvalidOperationException>(() => builder.SignPSBTInput(psbt.Inputs[0]));
			Assert.Empty(psbt.Inputs[0].PartialSigs);
			var matching = psbt.Clone();
			matching.Settings.SigningOptions.SigHash = SigHash.None;
			matching.Inputs[0].Sign(key);
			Assert.Equal(SigHash.None, matching.Inputs[0].PartialSigs[key.PubKey].SigHash);
			matching.Finalize();
			psbt.Inputs[0].SighashType = SigHash.All;
			psbt.SignWithKeys(key);
			psbt.Inputs[0].SighashType = SigHash.None;
			Assert.False(psbt.Inputs[0].TryFinalizeInput(out var errors));
			Assert.NotEmpty(errors);
			Assert.Throws<PSBTException>(() => builder.FinalizePSBT(psbt));
			Assert.Throws<PSBTException>(() => builder.FinalizePSBTInput(psbt.Inputs[0]));
			Assert.False(psbt.Inputs[0].IsFinalized());
			psbt.Inputs[0].SighashType = SigHash.All;
			Assert.True(psbt.TryFinalize(out _));
			psbt.Inputs[0].SighashType = SigHash.None;
			Assert.False(psbt.Inputs[0].TryFinalizeInput(out _));
		}

		[Fact]
		public void BuilderRejectsKnownSignatureWithWrongSighash()
		{
			using var key = new Key();
			var psbt = CreatePSBT(key, key.PubKey.WitHash.ScriptPubKey);
			var hash = psbt.Inputs[0].GetSignatureHash(SigHash.None, null);
			var signature = new TransactionSignature(key.Sign(hash), SigHash.None);
			psbt.Inputs[0].SighashType = SigHash.All;
			var builder = Network.Main.CreateTransactionBuilder();
			builder.AddKnownSignature(key.PubKey, signature, psbt.Inputs[0].PrevOut);
			Assert.Throws<PSBTException>(() => builder.SignPSBT(psbt));
			Assert.Empty(psbt.Inputs[0].PartialSigs);
		}

		sealed class NoRebuildPSBT : NBitcoin.BIP370.PSBT2
		{
			public NoRebuildPSBT(Transaction transaction, Network network) : base(transaction, network)
			{
			}

			internal override Transaction GetGlobalTransaction(bool @unsafe) =>
				throw new NotSupportedException("Sighash validation must not rebuild the transaction");
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void SighashValidationDoesNotRebuildTransaction(bool forkId)
		{
			var network = forkId ? Altcoins.BCash.Instance.Regtest : Network.Main;
			using var key = new Key();
			var transaction = network.CreateTransaction();
			transaction.Inputs.Add(OutPoint.Zero);
			transaction.Outputs.Add(Money.Coins(0.5m), key.PubKey.Hash.ScriptPubKey);
			var psbt = new NoRebuildPSBT(transaction, network);
			var input = psbt.Inputs[0];
			input.WitnessUtxo = new TxOut(Money.Coins(1), key.PubKey.WitHash.ScriptPubKey);
			input.SighashType = SigHash.All;
			var flag = forkId ? (SigHash)0x40 : (SigHash)0;
			var coin = input.GetCoin();
			input.CheckCompatibleSigHash(new SigningOptions(SigHash.All | flag), coin);
			input.PartialSigs.Add(key.PubKey, new TransactionSignature(key.Sign(uint256.One), SigHash.All | flag));
			Assert.Empty(input.CheckSanity());
			Assert.Throws<InvalidOperationException>(() => input.CheckCompatibleSigHash(new SigningOptions(SigHash.None | flag), coin));
			input.SighashType = SigHash.None;
			Assert.NotEmpty(input.CheckSanity());
		}

#if HAS_SPAN
		[Fact]
		public void TaprootCanTrimPreviousTransactionAndSignWithWitnessUtxo()
		{
			using var key = new Key();
			var psbt = CreatePSBT(key, key.PubKey.GetTaprootFullPubKey().ScriptPubKey);
			Assert.True(psbt.Inputs[0].TrySlimUTXO());
			Assert.Null(psbt.Inputs[0].NonWitnessUtxo);
			Assert.False(psbt.Inputs[0].IsNonWitnessUTXOMissing());
			Assert.Equal(Money.Coins(0.5m), psbt.GetFee());
			psbt.SignWithKeys(key).Finalize();
		}

		[Theory]
		[InlineData(PSBTVersion.PSBTv0)]
		[InlineData(PSBTVersion.PSBTv2)]
		public void EnforcesTaprootSighashDuringSigningAndFinalization(PSBTVersion version)
		{
			using var key = new Key();
			var psbt = CreatePSBT(key, key.PubKey.GetTaprootFullPubKey().ScriptPubKey, version);
			psbt.Inputs[0].TaprootSighashType = TaprootSigHash.All;
			Assert.Throws<InvalidOperationException>(() => psbt.Inputs[0].Sign(key));
			var builder = Network.Main.CreateTransactionBuilder().AddKeys(key.CreateTaprootKeyPair());
			Assert.Throws<InvalidOperationException>(() => builder.SignPSBT(psbt));
			Assert.Throws<InvalidOperationException>(() => builder.SignPSBTInput(psbt.Inputs[0]));
			Assert.Null(psbt.Inputs[0].TaprootKeySignature);
			var matching = psbt.Clone();
			matching.Settings.SigningOptions.TaprootSigHash = TaprootSigHash.All;
			matching.Inputs[0].Sign(key);
			Assert.Equal(TaprootSigHash.All, matching.Inputs[0].TaprootKeySignature.SigHash);
			matching.Finalize();
			psbt.Inputs[0].TaprootSighashType = TaprootSigHash.Default;
			psbt.SignWithKeys(key);
			psbt.Inputs[0].TaprootSighashType = TaprootSigHash.All;
			Assert.False(psbt.Inputs[0].TryFinalizeInput(out _));
			Assert.Throws<PSBTException>(() => builder.FinalizePSBT(psbt));
			psbt.Inputs[0].TaprootSighashType = TaprootSigHash.Default;
			Assert.True(psbt.TryFinalize(out _));
		}
#endif
	}
}
