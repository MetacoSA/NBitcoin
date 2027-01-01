using Xunit;
using Newtonsoft.Json.Linq;
using System.IO;
using System;
using NBitcoin.DataEncoders;
using NBitcoin.Protocol;
using System.Collections.Generic;
using System.Linq;
using static NBitcoin.Tests.Comparer;
using Xunit.Abstractions;

namespace NBitcoin.Tests
{
	public class PSBTTests
	{
		private const string TaprootKeyHex = "6bf657f19f5917eb6197ae123caf435611a1d35ba23a2d3394e579208d0f18d4";
		private readonly ITestOutputHelper Output;

		private static JObject testdata { get; }
		private static PSBTComparer ComparerInstance { get; }

		static PSBTTests()
		{
			testdata = JObject.Parse(File.ReadAllText("data/psbt.json"));
			ComparerInstance = new PSBTComparer();
		}
		public PSBTTests(ITestOutputHelper output)
		{
			Output = output;
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public static void ShouldThrowExceptionForInvalidData()
		{
			JArray invalidTestCases = (JArray)testdata["invalid"];
			foreach (string i in invalidTestCases)
			{
				Assert.Throws<FormatException>(() => PSBT.Parse(i, Network.Main));
			}
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public static void AcceptsExplicitVersionZero()
		{
			var tx = Network.Main.CreateTransaction();
			tx.Inputs.Add(OutPoint.Zero);
			var psbt = PSBT.FromTransaction(tx, Network.Main);
			psbt.Unknown.Add([PSBTConstants.PSBT_GLOBAL_VERSION], new byte[4]);
			Assert.Equal(PSBTVersion.PSBTv0, PSBT.Load(psbt.ToBytes(), Network.Main).Version);
		}

		[Theory]
		[InlineData(0)]
		[InlineData(2)]
		[Trait("UnitTest", "UnitTest")]
		public static void RoundTripsUnsignedTransactionWithoutInputs(int outputCount)
		{
			var tx = Network.Main.CreateTransaction();
			for (int i = 0; i < outputCount; i++)
				tx.Outputs.Add(Money.Zero, Script.Empty);
			var bytes = PSBT.FromTransaction(tx, Network.Main).ToBytes();
			var parsed = PSBT.Load(bytes, Network.Main);
			Assert.Empty(parsed.Inputs);
			Assert.Equal(outputCount, parsed.Outputs.Count);
			Assert.Equal(bytes, parsed.ToBytes());
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public static void RejectsTrailingBytesInUnsignedTransaction()
		{
			var tx = Network.Main.CreateTransaction();
			tx.Inputs.Add(OutPoint.Zero);
			var global = new Map();
			global.Add([PSBTConstants.PSBT_GLOBAL_UNSIGNED_TX], [.. tx.ToBytes(), 0]);
			Assert.Throws<FormatException>(() => PSBT.Load(SerializeMaps(global, new Map()), Network.Main));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public static void CombineKeepsTaprootOutputMetadata()
		{
			var tx = Network.Main.CreateTransaction();
			tx.Inputs.Add(OutPoint.Zero);
			tx.Outputs.Add(Money.Zero, Script.Empty);
			var psbt = PSBT.FromTransaction(tx, Network.Main);
			var other = psbt.Clone();
			var keyBytes = Encoders.Hex.DecodeData(TaprootKeyHex);
			var internalKey = new TaprootInternalPubKey(keyBytes);
			var key = new TaprootPubKey(keyBytes);
			var path = new TaprootKeyPath(RootedKeyPath.Parse("12345678/0"));
			other.Outputs[0].TaprootInternalKey = internalKey;
			other.Outputs[0].HDTaprootKeyPaths.Add(key, path);

			psbt.Combine(other);
			Assert.Equal(internalKey, psbt.Outputs[0].TaprootInternalKey);
			Assert.Equal(path, psbt.Outputs[0].HDTaprootKeyPaths[key]);
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public static void FinalizedInputDropsTaprootDerivationAndMerkleRoot()
		{
			var tx = Network.Main.CreateTransaction();
			tx.Inputs.Add(OutPoint.Zero);
			var input = PSBT.FromTransaction(tx, Network.Main).Inputs[0];
			var key = new TaprootPubKey(Encoders.Hex.DecodeData(TaprootKeyHex));
			input.HDTaprootKeyPaths.Add(key, new TaprootKeyPath(RootedKeyPath.Parse("12345678/0")));
			input.TaprootMerkleRoot = uint256.One;
			input.FinalScriptWitness = WitScript.Empty;
			input.ClearForFinalize();
			Assert.Empty(input.HDTaprootKeyPaths);
			Assert.Null(input.TaprootMerkleRoot);
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public static void RoundTripsPartialSignatureWithUncompressedKey()
		{
			var tx = Network.Main.CreateTransaction();
			tx.Inputs.Add(OutPoint.Zero);
			var psbt = PSBT.FromTransaction(tx, Network.Main);
			var pubKey = new Key().PubKey.Decompress();
			psbt.Inputs[0].PartialSigs.Add(pubKey, TransactionSignature.Empty);
			var parsed = PSBT.Load(psbt.ToBytes(), Network.Main);
			Assert.Equal(pubKey.ToBytes(), Assert.Single(parsed.Inputs[0].PartialSigs).Key.ToBytes());
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public static void RejectsTrailingBytesInFinalWitness()
		{
			var tx = Network.Main.CreateTransaction();
			tx.Inputs.Add(OutPoint.Zero);
			var psbt = PSBT.FromTransaction(tx, Network.Main);
			psbt.Inputs[0].Unknown.Add([PSBTConstants.PSBT_IN_SCRIPTWITNESS], [0, 0]);
			Assert.Throws<FormatException>(() => PSBT.Load(psbt.ToBytes(), Network.Main));
		}

		[Theory]
		[InlineData(PSBTConstants.PSBT_GLOBAL_VERSION, "0200000000")]
		[InlineData(0x06, "")] // Empty modifiable flags
		[InlineData(0x06, "0000")] // Two bytes of flags
		[InlineData(0x04, "0000")] // Input count with trailing byte
		[Trait("UnitTest", "UnitTest")]
		public static void RejectsIncorrectlySizedGlobalFields(byte key, string value)
		{
			var global = EmptyPSBTv2Globals();
			global[[key]] = Encoders.Hex.DecodeData(value);
			Assert.Throws<FormatException>(() => PSBT.Load(SerializeMaps(global), Network.Main));
		}

		private static byte[] SerializeMaps(params Map[] maps)
		{
			using var stream = new MemoryStream();
			stream.Write(Encoders.Hex.DecodeData("70736274ff"), 0, 5);
			foreach (var map in maps)
			{
				map.ToBytes(stream);
				stream.WriteByte(PSBTConstants.PSBT_SEPARATOR);
			}
			return stream.ToArray();
		}

		private static Map EmptyPSBTv2Globals()
		{
			var global = new Map();
			global.Add(PSBTConstants.PSBT_GLOBAL_VERSION, 2);
			global.Add(0x02, 2); // Transaction version
			global.Add(0x04, new VarInt(0)); // Input count
			global.Add(0x05, new VarInt(0)); // Output count
			return global;
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public static void RejectsMissingAndExtraPSBTv2Maps()
		{
			var global = EmptyPSBTv2Globals();
			Assert.Throws<FormatException>(() => PSBT.Load(SerializeMaps(global, new Map()), Network.Main));
			global[[0x04]] = [1];
			Assert.Throws<FormatException>(() => PSBT.Load(SerializeMaps(global), Network.Main));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public static void RejectsOversizedTaprootOutputLeafHashVector()
		{
			AssertMalformedTaprootOutput([0xfe, 0x00, 0x00, 0x40, 0x00]);
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public static void RejectsTruncatedTaprootOutputLeafHashVector()
		{
			AssertMalformedTaprootOutput([0x02, .. new byte[36]]);
		}

		private static void AssertMalformedTaprootOutput(byte[] value)
		{
			var transaction = Network.Main.CreateTransaction();
			transaction.Inputs.Add(OutPoint.Zero);
			transaction.Outputs.Add(Money.Zero, Script.Empty);
			var psbt = PSBT.FromTransaction(transaction, Network.Main);
			var pubkey = Encoders.Hex.DecodeData(TaprootKeyHex);
			psbt.Outputs[0].Unknown.Add([PSBTConstants.PSBT_OUT_TAP_BIP32_DERIVATION, .. pubkey], value);

			Assert.Throws<FormatException>(() => PSBT.Load(psbt.ToBytes(), Network.Main));
		}

		[Theory]
		[InlineData(PSBTVersion.PSBTv0)]
		[InlineData(PSBTVersion.PSBTv2)]
		[Trait("UnitTest", "UnitTest")]
		public static void RejectsMissingFinalMapSeparator(PSBTVersion version)
		{
			var transaction = Network.Main.CreateTransaction();
			transaction.Inputs.Add(OutPoint.Zero);
			transaction.Outputs.Add(Money.Zero, Script.Empty);
			var psbt = PSBT.FromTransaction(transaction, Network.Main, version);
			psbt.Outputs[0].Unknown.Add([0xfc], [0x01, 0x00]);
			var bytes = psbt.ToBytes();

			Assert.Equal(bytes, PSBT.Load(bytes, Network.Main).ToBytes());
			Assert.Throws<FormatException>(() => PSBT.Load(bytes.Take(bytes.Length - 1).ToArray(), Network.Main));
		}

		[Theory]
		[InlineData(PSBTVersion.PSBTv0)]
		[InlineData(PSBTVersion.PSBTv2)]
		[Trait("UnitTest", "UnitTest")]
		public static void RejectsTrailingBytesInWitnessUtxo(PSBTVersion version)
		{
			var transaction = Network.Main.CreateTransaction();
			transaction.Inputs.Add(OutPoint.Zero);
			transaction.Outputs.Add(Money.Zero, Script.Empty);
			var psbt = PSBT.FromTransaction(transaction, Network.Main, version);
			var txout = new TxOut(Money.Coins(1), Script.Empty);
			psbt.Inputs[0].WitnessUtxo = txout;

			Assert.Equal(txout.ToBytes(), PSBT.Load(psbt.ToBytes(), Network.Main).Inputs[0].WitnessUtxo.ToBytes());
			psbt.Inputs[0].WitnessUtxo = null;
			psbt.Inputs[0].Unknown.Add([PSBTConstants.PSBT_IN_WITNESS_UTXO], [.. txout.ToBytes(), 0x00]);

			Assert.Throws<FormatException>(() => PSBT.Load(psbt.ToBytes(), Network.Main));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public static void CanDeriveHDKey()
		{
			var k = new ExtKey();
			var kwif = k.GetWif(Network.Main);
			var pk = k.Neuter();
			var pkwif = pk.GetWif(Network.Main);
			static void AssertEqualKey(IHDKey a, IHDKey b)
			{
				Assert.Equal(a.GetPublicKey(), b.GetPublicKey());
			}
			AssertEqualKey(((IHDKey)k).Derive(new KeyPath("1")), ((IHDKey)pk).Derive(new KeyPath("1")));
			AssertEqualKey(((IHDKey)kwif).Derive(new KeyPath("1")), ((IHDKey)pkwif).Derive(new KeyPath("1")));
			AssertEqualKey(((IHDKey)k).Derive(new KeyPath("1")), ((IHDKey)kwif).Derive(new KeyPath("1")));
			Assert.Null(((IHDKey)pk).Derive(new KeyPath("1'")));
			Assert.Null(((IHDKey)pkwif).Derive(new KeyPath("1'")));
			Assert.NotNull(((IHDKey)k).Derive(new KeyPath("1'")));
			Assert.NotNull(((IHDKey)kwif).Derive(new KeyPath("1'")));
		}

		[Theory]
		[InlineData(PSBTVersion.PSBTv0)]
		[InlineData(PSBTVersion.PSBTv2)]
		[Trait("UnitTest", "UnitTest")]
		public static void ShouldCalculateBalanceOfHDKey(PSBTVersion version)
		{
			foreach (var network in new[] { Network.Main, Altcoins.BGold.Instance.Mainnet })
			{
				var aliceMaster = new ExtKey();
				var bobMaster = new ExtKey();

				var alice = aliceMaster.Derive(new KeyPath("1'/2/3"));
				var bob = bobMaster.Derive(new KeyPath("4/5/6"));

				var funding = network.CreateTransaction();
				funding.Inputs.Add();
				funding.Outputs.Add(Money.Coins(1.0m), alice);
				funding.Outputs.Add(Money.Coins(1.5m), bob);

				var coins = funding.Outputs.AsCoins().ToArray();
				var aliceCoin = coins[0];
				var bobCoin = coins[1];

				TransactionBuilder builder = network.CreateTransactionBuilder();
				builder.SetGroupName("Alice");
				builder.AddCoins(aliceCoin);
				builder.AddKeys(alice);
				builder.Send(new Key(), Money.Coins(0.2m));
				builder.Send(new Key(), Money.Coins(0.1m));
				builder.Send(bob, Money.Coins(0.123m));
				builder.SetChange(alice);

				builder.Then();
				builder.SetGroupName("Bob");
				builder.AddCoins(bobCoin);
				builder.AddKeys(bob);
				builder.Send(new Key(), Money.Coins(0.25m));
				builder.Send(new Key(), Money.Coins(0.01m));
				builder.SetChange(bob);
				builder.SendFees(Money.Coins(0.001m));

				var psbt = builder.BuildPSBT(false, version);
				psbt.AddKeyPath(aliceMaster, new KeyPath("1'/2/3"));
				psbt.AddKeyPath(bobMaster, new KeyPath("4/5/6"));

				var actualBalance = psbt.GetBalance(ScriptPubKeyType.Legacy, aliceMaster);
				var expectedChange = aliceCoin.Amount - (Money.Coins(0.2m) + Money.Coins(0.1m) + Money.Coins(0.123m));
				var expectedBalance = -aliceCoin.Amount + expectedChange;
				Assert.Equal(expectedBalance, actualBalance);
				// We can't derive Alice's balance from the xpub only
				Assert.Equal(Money.Zero, psbt.GetBalance(ScriptPubKeyType.Legacy, aliceMaster.Neuter()));

				actualBalance = psbt.GetBalance(ScriptPubKeyType.Legacy, bobMaster);
				expectedChange = bobCoin.Amount - (Money.Coins(0.25m) + Money.Coins(0.01m) + Money.Coins(0.001m)) + Money.Coins(0.123m);
				expectedBalance = -bobCoin.Amount + expectedChange;
				Assert.Equal(expectedBalance, actualBalance);
				Assert.Equal(expectedBalance, psbt.GetBalance(ScriptPubKeyType.Legacy, bobMaster.Neuter()));

				Assert.False(psbt.TryGetFee(out _));
				Assert.False(psbt.IsReadyToSign());
				psbt.Settings.AllowUntrustedFeeCalculation = true;
				Assert.True(psbt.TryGetFee(out _));
				psbt.Settings.AllowUntrustedFeeCalculation = false;
				Assert.False(psbt.TryGetFee(out _));
				psbt.AddTransactions(funding);
				Assert.True(psbt.TryGetFee(out var fee));
				Assert.True(psbt.IsReadyToSign());
				Assert.Equal(Money.Coins(0.001m), fee);

				Assert.True(psbt.TryGetEstimatedFeeRate(out var estimated));

				psbt.SignAll(ScriptPubKeyType.Legacy, bobMaster);
				psbt.SignAll(ScriptPubKeyType.Legacy, aliceMaster);
				// Twice should be no-op
				psbt.SignAll(ScriptPubKeyType.Legacy, bobMaster);

				psbt.Finalize();
				var result = psbt.ExtractTransaction();
				Assert.True(builder.Verify(result));
			}
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CantCalculateUnsafeFee()
		{
			var funding = Network.Main.Consensus.ConsensusFactory.CreateTransaction();
			funding.Inputs.Add(OutPoint.Zero);
			funding.Outputs.Add(new TxOut(Money.Coins(1.0m), new Key()));

			var tx = Network.Main.Consensus.ConsensusFactory.CreateTransaction();
			tx.Inputs.Add(funding, 0);
			tx.Outputs.Add(new TxOut(Money.Coins(0.5m), new Key()));

			var psbt = PSBT.FromTransaction(tx, Network.Main);
			Assert.False(psbt.TryGetFee(out _));
			Assert.False(psbt.TryGetVirtualSize(out _));

			psbt.AddCoins(funding.Outputs.AsCoins().ToArray());
			Assert.False(psbt.TryGetFee(out _));
			Assert.True(psbt.TryGetVirtualSize(out _));

			psbt.AddTransactions(funding);
			Assert.True(psbt.TryGetFee(out _));
			Assert.True(psbt.TryGetVirtualSize(out _));

			psbt.Inputs[0].NonWitnessUtxo = tx;
			Assert.False(psbt.TryGetFee(out _));
			Assert.NotEmpty(psbt.Inputs[0].CheckSanity());
			psbt.Inputs[0].NonWitnessUtxo = funding;
			Assert.True(psbt.TryGetFee(out _));
			Assert.Empty(psbt.Inputs[0].CheckSanity());
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void PSBTInputRejectsConflictingWitnessUtxo()
		{
			var funding = Network.Main.CreateTransaction();
			funding.Inputs.Add(OutPoint.Zero);
			funding.Outputs.Add(Money.Coins(1), new Key().PubKey.WitHash.ScriptPubKey);
			var spending = Network.Main.CreateTransaction();
			spending.Inputs.Add(funding, 0);
			spending.Outputs.Add(Money.Coins(0.5m), new Key());
			var input = PSBT.FromTransaction(spending, Network.Main).Inputs[0];
			input.NonWitnessUtxo = funding;

			foreach (var conflicting in new[]
			{
				new TxOut(Money.Coins(2), funding.Outputs[0].ScriptPubKey),
				new TxOut(funding.Outputs[0].Value, new Key())
			})
			{
				input.WitnessUtxo = conflicting;
				Assert.Contains(input.CheckSanity(), e => e.Message.Contains("witness_utxo does not match"));
			}

			input.WitnessUtxo = funding.Outputs[0].Clone();
			Assert.Empty(input.CheckSanity());
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void TrySlimUtxoUsesNonWitnessUtxoOutput()
		{
			var funding = Network.Main.CreateTransaction();
			funding.Inputs.Add(OutPoint.Zero);
			funding.Outputs.Add(Money.Coins(1), new Key().PubKey.WitHash.ScriptPubKey);
			var spending = Network.Main.CreateTransaction();
			spending.Inputs.Add(funding, 0);
			spending.Outputs.Add(Money.Coins(0.5m), new Key());
			var input = PSBT.FromTransaction(spending, Network.Main).Inputs[0];
			input.NonWitnessUtxo = funding;
			input.WitnessUtxo = new TxOut(Money.Coins(2), new Key());

			Assert.True(input.TrySlimUTXO());
			Assert.Null(input.NonWitnessUtxo);
			Assert.Equal(funding.Outputs[0].ToBytes(), input.WitnessUtxo.ToBytes());
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void TransactionBuilderRejectsConflictingCoinsFromPSBT()
		{
			var outpoint = new OutPoint(RandomUtils.GetUInt256(), 0);
			var trustedTxOut = new TxOut(Money.Coins(1.0m), new Key());

			foreach (var conflictingTxOut in new[]
			{
				new TxOut(Money.Coins(2.0m), trustedTxOut.ScriptPubKey),
				new TxOut(trustedTxOut.Value, new Key())
			})
			{
				var transaction = Network.Main.CreateTransaction();
				transaction.Inputs.Add(outpoint);
				transaction.Outputs.Add(Money.Coins(0.5m), new Key());
				var psbt = PSBT.FromTransaction(transaction, Network.Main);
				psbt.Inputs[0].WitnessUtxo = conflictingTxOut;

				var builder = Network.Main.CreateTransactionBuilder();
				builder.AddCoin(new Coin(outpoint, trustedTxOut));
				var exception = Assert.Throws<InvalidOperationException>(() => builder.AddCoins(psbt));
				Assert.Contains("different amount or scriptPubKey", exception.Message);
				Assert.Same(trustedTxOut, builder.FindCoin(outpoint).TxOut);
			}
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void TransactionBuilderAllowsIdenticalCoinFromPSBT()
		{
			var outpoint = new OutPoint(RandomUtils.GetUInt256(), 0);
			var trustedTxOut = new TxOut(Money.Coins(1.0m), new Key());
			var identicalTxOut = trustedTxOut.Clone();
			var transaction = Network.Main.CreateTransaction();
			transaction.Inputs.Add(outpoint);
			transaction.Outputs.Add(Money.Coins(0.5m), new Key());
			var psbt = PSBT.FromTransaction(transaction, Network.Main);
			psbt.Inputs[0].WitnessUtxo = identicalTxOut;

			var builder = Network.Main.CreateTransactionBuilder();
			builder.AddCoin(new Coin(outpoint, trustedTxOut));
			builder.AddCoins(psbt);

			Assert.Same(identicalTxOut, builder.FindCoin(outpoint).TxOut);
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void TransactionBuilderCanUpdateOptionsForIdenticalCoin()
		{
			var key = new Key();
			var coin = new Coin(new OutPoint(RandomUtils.GetUInt256(), 0), new TxOut(Money.Coins(1.0m), key));
			var identicalCoin = new Coin(coin.Outpoint, coin.TxOut.Clone());
			var updatedSequence = new Sequence(42);
			var builder = Network.Main.CreateTransactionBuilder();
			builder.AddCoin(coin, new CoinOptions { Sequence = new Sequence(21) });
			builder.AddCoin(identicalCoin, new CoinOptions { Sequence = updatedSequence });
			builder.Send(new Key(), Money.Coins(0.5m));
			builder.SendFees(Money.Coins(0.001m));
			builder.SetChange(key);

			var transaction = builder.BuildTransaction(false);

			Assert.Same(identicalCoin, builder.FindCoin(coin.Outpoint));
			Assert.Equal(updatedSequence, transaction.Inputs.Single().Sequence);
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void TransactionBuilderValidatesDuplicateCoinsAcrossGroups()
		{
			var outpoint = new OutPoint(RandomUtils.GetUInt256(), 0);
			var txOut = new TxOut(Money.Coins(1.0m), new Key());
			var builder = Network.Main.CreateTransactionBuilder();
			builder.CoinFinder = _ => throw new InvalidOperationException("CoinFinder should not be called");
			builder.AddCoin(new Coin(outpoint, txOut));
			builder.Then().AddCoin(new Coin(outpoint, txOut.Clone()));

			foreach (var conflictingTxOut in new[]
			{
				new TxOut(Money.Coins(2.0m), txOut.ScriptPubKey),
				new TxOut(txOut.Value, new Key())
			})
			{
				builder.Then();
				var exception = Assert.Throws<InvalidOperationException>(() => builder.AddCoin(new Coin(outpoint, conflictingTxOut)));
				Assert.Contains("different amount or scriptPubKey", exception.Message);
			}
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void PSBTParsingShouldUseTheRightConsensusFactory()
		{
			var psbt = PSBT.Parse("cHNidP8BAKABAAAAAjzOZOqTmzoqy7rQ1KHnIkaak0mSVzPv5DtvPTvCjAzKAAAAAAD9////RNxEkYoZ/DN8b5DqBHJyUlqw+YOPV2y//wY3S8Z/Ig4BAAAAAP3///8C3JQwAQAAAAAZdqkUwH39zhYQLTpA+yZ9SSHkq9y1rEGIrADh9QUAAAAAGXapFBv+ozFlGBoA7+st28C45qrqFdp8iKwAAAAAAAEA/XQBAgAAAAL+IKvJIVWjWY0mFK0l1+bcEV3NJ1DR9a6BVgxPopR1AwEAAABqRzBEAiBKMOFJ7341UHGSq2mMsu7Tuup/WrWcG3opc4qCizsZEQIgWfbIISu7W1iRKlXgAODKCKxu2pGuGcwsl2Ke2tXExJoBIQOZcYGogH0HL1t2R5WnhUBgEYChDJRerjr6LsZmZy7t0/7///+tNbQ5jJd/4ZXJszKPaLa/RRRoLxbfTFiO6UKdTyiVdAAAAABqRzBEAiBYvo6rVsaNEqtJcXttj0rg+hTjxGkAUlATmqr57SrWlwIgTaYBzvfyPooGjY3LN0NX71cAgZL+jBmAa6nOsrlUpbkBIQOZcYGogH0HL1t2R5WnhUBgEYChDJRerjr6LsZmZy7t0/7///8CcN/1BQAAAAAZdqkUsOguNJiSLxXVqfzkyYiFcJv0vgiIrADh9QUAAAAAGXapFK831Px/KVRlHDKICTeChruGMg/JiKzG0B8AIgICFN+otSuSoj/5zbp0H1MtD+edEx7WwLsvnrLEfbCjErRIMEUCIQD2yd+PvhvjpxmFcFDFv3owFleCr4IzRwHwTovk/S7y7wIgCWgmH6WHRuf0++LouAJuWKJ7pjPD4W53UXkz7WmtfvQBIgYCFN+otSuSoj/5zbp0H1MtD+edEx7WwLsvnrLEfbCjErQYChHi6CwAAIABAACAAAAAgAEAAAAKAAAAAAEA/XUBAQAAAALcjOdC7uRb/bqGnrU6Il6jcdZFeePGFZmkB4UNnwrfGgEAAABqRzBEAiB4ubLFsMIdUKl2SmGhNKdT1fTc46Ir4m2cFM9D8dtB7AIgL4cD2sSqPAdqPldtviV8dHqkjjrdXNrDkAbxjAZQzgABIQONBtYWZOSeDXT/eNAQoIcQYSwtwvkfse9m5wEgxkz4n/3////cjOdC7uRb/bqGnrU6Il6jcdZFeePGFZmkB4UNnwrfGgAAAABrSDBFAiEAndyxtsqQ+aB6s5FaGBhmQhOwhm35TOImMBEDF9jjV5oCIBg+0GQYIGvUWqXaGGxCDsngiWy5P0Tk+ngtuDCWzREpASEC55mD+vA5xSJmYvfcsYH5sykhFnsJdujFPhn2Fg+5HL39////AgDh9QUAAAAAGXapFKBSbBywL1pp4x1JqqX4jFKm2ZTdiKyEKDEBAAAAABl2qRS+dL66EpzsCxfpNVycmI5NNtKDWIisAAAAACICAkOieg7z1fAIG2cfcLj+ZFJ3L3L+yVk1tRApOHz8UwOQSDBFAiEA1bv9YiUDip8YfrBZjv76N783CQSzhj8ykdOQvpALOsECIHKAkrHCNhkF7hN6Eng11IJeqDgxEtZpFt0mGvP5xokKASIGAkOieg7z1fAIG2cfcLj+ZFJ3L3L+yVk1tRApOHz8UwOQGAoR4ugsAACAAQAAgAAAAIABAAAABwAAAAAiAgJbvS/OS/2Jnwd/aGbOJmqXrgL9YcYFarUm+ahIBAuwQBgKEeLoLAAAgAEAAIAAAACAAQAAAAsAAAAAIgID37dgjfw4pjjnV4nSdpZ4XTGqMYRLYeNuQaCD0YMtOOIYChHi6CwAAIABAACAAAAAgAAAAAAQAAAAAA==",
				Altcoins.AltNetworkSets.Groestlcoin.Testnet);
			var errors = psbt.CheckSanity();
			Assert.Empty(errors);

			psbt = PSBT.Parse("cHNidP8BAHEBAAAAAa5DWRuSCbbha7kDIp/LMMEZCYyyX4S6cBp7zWulUa/MAQAAAAD/////AhEoKgQAAAAAFgAU7nHAKjqvWjNf/8RQqlA77gFfVZcALTEBAAAAABYAFJetm1OALTie8TP5CY3/moUsteKlAAAAAAABAR8ljFsFAAAAABYAFO5xwCo6r1ozX//EUKpQO+4BX1WXIgIC1S6EeEs43Kpiqww0O0noYaUxYubyjtkZJIDCLyZBbx1HMEQCIG2DB/kiJIemnd1io2FH5YfmYbaYoUs0Yx5rujhTrYYJAiAM5uVbmbELCKssXXeVjKeD7hggtghj2OZcTIezwgfoTAEiBgLVLoR4SzjcqmKrDDQ7SehhpTFi5vKO2RkkgMIvJkFvHRgDOcj3VAAAgAEAAIAAAACAAQAAAAEAAAAAIgIC1S6EeEs43Kpiqww0O0noYaUxYubyjtkZJIDCLyZBbx0YAznI91QAAIABAACAAAAAgAEAAAABAAAAAAA=", Altcoins.AltNetworkSets.Groestlcoin.Testnet);
			psbt.Finalize(); // Should be valid transaction
			psbt.ExtractTransaction();
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanParsePSBT()
		{
			// Taproot with sigHash 0
			var psbt = PSBT.Parse("cHNidP8BAF4CAAAAAe3shDVZIXqXL+46CRSjwA9SVo3iBRYFn0x9SArAoHNfAAAAAAD9////AfpzDQAAAAAAIlEg0pT76srN3aUCY8U90B16YgiXAtrGt3bsYAMPxw0HEX4B9ioATwEENYfPA3kchbmAAAAAtS9Kup2TsHwvTkC0i1JPnc9axhJCYGtDFaWXp7cvjykCvmq8nXhJGL60ul0zP/G8YxcLCvtysjJ4UnYpgypWJ7oQTMf/ZVYAAIABAACAAAAAgAABAStAQg8AAAAAACJRIPO/0nlvtp0M9Skzx4npnrp/Gsl7hiT+N8Og6Hhp2VI9AQMEAAAAACEW8ODTatWV7S7MO5eVQ+CRiVSNjNl8r+GnnPRade0s738ZAEzH/2VWAACAAQAAgAAAAIAAAAAAAQAAAAEXIPDg02rVle0uzDuXlUPgkYlUjYzZfK/hp5z0WnXtLO9/ACEH9/OoRyEEtWoOFqufEuYWnZMt0wN1J6043WnlDj+/qTIZAEzH/2VWAACAAQAAgAAAAIAAAAAAAwAAAAEFIPfzqEchBLVqDharnxLmFp2TLdMDdSetON1p5Q4/v6kyAA==", Network.RegTest);
			Assert.Equal(TaprootSigHash.Default, psbt.Inputs[0].TaprootSighashType);

			// Signed with Taproot sighash 0 (keypath)
			psbt = PSBT.Parse("cHNidP8BAF4CAAAAAe3shDVZIXqXL+46CRSjwA9SVo3iBRYFn0x9SArAoHNfAAAAAAD9////AfpzDQAAAAAAIlEg0pT76srN3aUCY8U90B16YgiXAtrGt3bsYAMPxw0HEX4B9ioATwEENYfPA3kchbmAAAAAtS9Kup2TsHwvTkC0i1JPnc9axhJCYGtDFaWXp7cvjykCvmq8nXhJGL60ul0zP/G8YxcLCvtysjJ4UnYpgypWJ7oQTMf/ZVYAAIABAACAAAAAgAABAStAQg8AAAAAACJRIPO/0nlvtp0M9Skzx4npnrp/Gsl7hiT+N8Og6Hhp2VI9AQMEAAAAAAETQO3wI7BGFR3JXKOKh48CyH7A27LwAG6xql4YOH4y04wbtCiqSyg8l5qJD4Op++BSa3xbq9YBzXvy3Prf00/KCOkhFvDg02rVle0uzDuXlUPgkYlUjYzZfK/hp5z0WnXtLO9/GQBMx/9lVgAAgAEAAIAAAACAAAAAAAEAAAABFyDw4NNq1ZXtLsw7l5VD4JGJVI2M2Xyv4aec9Fp17SzvfwABBSD386hHIQS1ag4Wq58S5hadky3TA3UnrTjdaeUOP7+pMiEH9/OoRyEEtWoOFqufEuYWnZMt0wN1J6043WnlDj+/qTIZAEzH/2VWAACAAQAAgAAAAIAAAAAAAwAAAAA=", Network.RegTest);
			Assert.NotNull(psbt.Inputs[0].TaprootKeySignature);
#if HAS_SPAN
			psbt.Finalize();
#endif
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public static void ShouldParseValidDataDeterministically()
		{
			JArray validTestCases = (JArray)testdata["valid"];
			foreach (string i in validTestCases)
			{
				var psbt = PSBT.Parse(i, Network.Main);
				var psbtBase64 = Encoders.Base64.EncodeData(psbt.ToBytes());
				var psbt2 = PSBT.Parse(psbtBase64, Network.Main);
				Assert.Equal(psbt, psbt2, ComparerInstance);
			}
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void FixVersionParsingBug()
		{
			var tx = Transaction.Parse("39a75f190001010000000000000000000000000000000000000000000000000000000000000000ffffffff4903d7ae0d04970a256861627a637862fabe6d6d86846e235af48afb776d0a32cb278930b7dd601fb0e05011789ef233a3e0e7d1010000000000000012b299f4e40000000000ffffffffffffffff02ec12bb1200000000160014b6f3cfc20084e3b9f0d12b0e6f9da8fcbcf5a2d90000000000000000266a24aa21a9edc8a9c6157fb538507480083f8f5144e2f73d1bd9b6b5fabde17bd08ff524b7100120000000000000000000000000000000000000000000000000000000000000000000000000", Network.Main);
			Assert.Equal("889d4fed1ec4a775d02082b5ff727f48d93013469db709d8d435e15b173118f3", tx.GetHash().ToString());
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void AddCoinsShouldNotRemoveInfoFromPSBT()
		{
			var psbt = PSBT.Parse("cHNidP8BAMUCAAAAAjm0TK7iZu3RS16BLuYL/CR9HY2eRlQGVx1xewU1T6xAAAAAAAD/////PihXS4IEUUJG1EFDdW5EFGD5OzzgIw6rEhOqlpqitZwAAAAAAP////8DUsXrCwAAAAAiACBVmZAFkOU/PQ6UIMllsbJV7/ifdH/k6CcJKv1Gl9YgiOHc9QUAAAAAFgAUIGAQWuW00fyrWEvq9QZQ7AlcoTQt3PUFAAAAABYAFO4+pJ5Q9U7MVK33/5A1rt6OUFzxAAAAAAABAR8AwusLAAAAABYAFGqIBjv6pJ8EyEQk21oyoAyCYPu4AAEBIADC6wsAAAAAF6kUL7E4PUEaMOH84KTEW0txEy9hSw2HAQQiACANm5rxqXLoh2DLZbduH7R6USCVuyMAEqh+2x3OYLp7gQAAAAA=", Network.Main);
			Assert.True(psbt.TryGetFinalizedHash(out var actualHash));
			Assert.Equal(new uint256("5d7bd33c258e0d7a1ac806304d9ab1b518cd0ab194f01248be9b52c704cc5fb7"), actualHash);
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CalculateFinalizedHashCorrectly()
		{
			var psbt = PSBT.Parse("cHNidP8BAMUCAAAAAjm0TK7iZu3RS16BLuYL/CR9HY2eRlQGVx1xewU1T6xAAAAAAAD/////PihXS4IEUUJG1EFDdW5EFGD5OzzgIw6rEhOqlpqitZwAAAAAAP////8DUsXrCwAAAAAiACBVmZAFkOU/PQ6UIMllsbJV7/ifdH/k6CcJKv1Gl9YgiOHc9QUAAAAAFgAUIGAQWuW00fyrWEvq9QZQ7AlcoTSm2/UFAAAAABYAFO4+pJ5Q9U7MVK33/5A1rt6OUFzxAAAAAAABAFICAAAAAbNOQ0W2oHIm8aqR8lFQlldP1gme7xzZiFyNBp5RmM92AAAAAAAAAAAAAQDC6wsAAAAAFgAUaogGO/qknwTIRCTbWjKgDIJg+7gAAAAAAAEBIADC6wsAAAAAF6kUL7E4PUEaMOH84KTEW0txEy9hSw2HAQBTAgAAAAGzTkNFtqByJvGqkfJRUJZXT9YJnu8c2YhcjQaeUZjPdgAAAAAAAAAAAAEAwusLAAAAABepFC+xOD1BGjDh/OCkxFtLcRMvYUsNhwAAAAABBCIAIA2bmvGpcuiHYMtlt24ftHpRIJW7IwASqH7bHc5gunuBAAAAAA==", Network.Main);
			psbt.AssertSanity();
			Assert.True(psbt.TryGetFinalizedHash(out var actualHash));
			Assert.Equal(new uint256("de509e9a6873ca54953a1e69df66bdda3a9e9b296cb3bbeddaffad61a2a25721"), actualHash);

			// This PSBT is finalized, but missing the FinalScriptSig while being P2SH, so there must be something missing
			psbt = PSBT.Parse("cHNidP8BAMUCAAAAAjm0TK7iZu3RS16BLuYL/CR9HY2eRlQGVx1xewU1T6xAAAAAAAD/////PihXS4IEUUJG1EFDdW5EFGD5OzzgIw6rEhOqlpqitZwAAAAAAP////8DUsXrCwAAAAAiACBVmZAFkOU/PQ6UIMllsbJV7/ifdH/k6CcJKv1Gl9YgiOHc9QUAAAAAFgAUIGAQWuW00fyrWEvq9QZQ7AlcoTSm2/UFAAAAABYAFO4+pJ5Q9U7MVK33/5A1rt6OUFzxAAAAAAABAFICAAAAAbNOQ0W2oHIm8aqR8lFQlldP1gme7xzZiFyNBp5RmM92AAAAAAAAAAAAAQDC6wsAAAAAFgAUaogGO/qknwTIRCTbWjKgDIJg+7gAAAAAAQhrAkcwRAIgTtzpX90hQU00ur2DPXOZkBMXjNrEW+76cQkr6k1kntkCIE2RVauwzntgDCIjD8oiy3Aa3vd+G1POBgxKHTbLxaYoASECAclP4nUttStBOIr13akOh+b4PaX1mtGAjNLCNZmv/AsAAQBTAgAAAAGzTkNFtqByJvGqkfJRUJZXT9YJnu8c2YhcjQaeUZjPdgAAAAAAAAAAAAEAwusLAAAAABepFC+xOD1BGjDh/OCkxFtLcRMvYUsNhwAAAAABCNoEAEcwRAIgAn6VAAmlfVenn81OzH5bTQvqsWGmgDLNFOmDNiPU668CIB2lAu7gf2vXOuHARm1XOVRn9ApmwXHUWk2VnpI4qarGAUcwRAIgYbF54sTODDXxyu1hgFeDgFnj8vIiT32QIO5wYfM4KK8CIA2vIMATbqXK14uL00cX7VOgizSraeDvnPHnMKU1M72oAUdSIQJX9gQalUVw7G/bOOig6t7gy8aZrhPkuqDXVYOI6urtgCECKpV4nSq48v2Ruf+0l87cbH9aWBEsHUcO9U6QL5Q7iH9SrgAAAAA=", Network.Main);
			Assert.False(psbt.TryGetFinalizedHash(out actualHash));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void ShouldPreserveOriginalTxPropertyAsPossible()
		{
			var keys = new Key[] { new Key(), new Key(), new Key() }.Select(k => k.GetWif(Network.RegTest)).ToArray();
			var redeem = PayToMultiSigTemplate.Instance.GenerateScriptPubKey(3, keys.Select(k => k.PubKey).ToArray());
			var network = Network.Main;
			var funds = CreateDummyFunds(network, keys, redeem);

			// 1. without signature nor scripts.
			var tx = CreateTxToSpendFunds(funds, keys);

			// 2. with (unsigned) scriptSig and witness.
			tx = CreateTxToSpendFunds(funds, keys);
			var psbt = PSBT.FromTransaction(tx, Network.Main).AddCoins(funds).AddScripts(redeem);
			Assert.Null(psbt.Inputs[0].FinalScriptSig); // it is not finalized since it is not signed
			Assert.Null(psbt.Inputs[1].FinalScriptWitness); // This too
			Assert.NotNull(psbt.Inputs[2].RedeemScript); // But it holds redeem script.
			Assert.NotNull(psbt.Inputs[3].WitnessScript); // And witness script.
			Assert.NotNull(psbt.Inputs[5].WitnessScript); // even in p2sh-nested-p2wsh
			Assert.NotNull(psbt.Inputs[5].RedeemScript);

			// 3. with finalized scriptSig and witness
			tx = CreateTxToSpendFunds(funds, keys);
			psbt = PSBT.FromTransaction(tx, Network.Main)
				.AddCoins(funds)
				.AddScripts(redeem, keys[0].PubKey.WitHash.ScriptPubKey)
				.SignWithKeys(keys)
				.Finalize();

			Assert.NotNull(psbt.Inputs[0].FinalScriptSig); // it should be finalized
			Assert.NotNull(psbt.Inputs[0].NonWitnessUtxo);
			Assert.NotNull(psbt.Inputs[1].FinalScriptWitness); // p2wpkh too
			Assert.NotNull(psbt.Inputs[1].WitnessUtxo);
			Assert.Null(psbt.Inputs[2].RedeemScript);
			Assert.Null(psbt.Inputs[3].WitnessScript);

			Assert.NotNull(psbt.Inputs[4].FinalScriptSig); // Same principle holds for p2sh-nested version.
			Assert.NotNull(psbt.Inputs[4].FinalScriptWitness);
			Assert.Null(psbt.Inputs[5].WitnessScript);
			Assert.Null(psbt.Inputs[5].RedeemScript);

			Assert.Empty(psbt.Inputs[2].PartialSigs); // It can not hold partial_sigs
			Assert.Empty(psbt.Inputs[3].PartialSigs); // Even in p2wsh
			Assert.Empty(psbt.Inputs[5].PartialSigs); // And p2sh-p2wsh
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanUpdate()
		{
			var network = Network.Main;
			var alice = new BitcoinSecret("L23Ng7B8iXTcQ9emwDYpabUJVsxDQDxKwePrTwAZo1VT9xcDPfBF", network);
			var bob = new BitcoinSecret("L2nRrbzZytXSTjn95a4droGrAj5uwSEeG3JUHeNwdB9pUHu8Znjo", network);
			var carol = new BitcoinSecret("KzHNhJn4P3FML22cQ9yr6rc35hmTPwVmaCnXkc114fQ8ZKRR9hoK", network);
			var keys = new[] { alice, bob, carol };
			var redeem = PayToMultiSigTemplate.Instance.GenerateScriptPubKey(3, keys.Select(k => k.PubKey).ToArray());
			var funds = CreateDummyFunds(network, keys, redeem);

			var tx = CreateTxToSpendFunds(funds, keys);
			var coins = DummyFundsToCoins(funds, redeem, alice);
			var psbtWithCoins = PSBT.FromTransaction(tx, Network.Main)
				.AddCoins(coins);

			foreach (var input in psbtWithCoins.Inputs)
				Assert.NotNull(input.WitnessUtxo);

			// Check if it holds scripts as expected.
			Assert.Null(psbtWithCoins.Inputs[0].RedeemScript); // p2pkh
			Assert.Null(psbtWithCoins.Inputs[0].WitnessScript); // p2pkh
			Assert.Null(psbtWithCoins.Inputs[1].WitnessScript); // p2wpkh
			Assert.NotNull(psbtWithCoins.Inputs[2].RedeemScript); // p2sh
			Assert.NotNull(psbtWithCoins.Inputs[4].RedeemScript); // p2sh-p2wpkh
			Assert.NotNull(psbtWithCoins.Inputs[5].RedeemScript); // p2sh-p2wsh
			Assert.NotNull(psbtWithCoins.Inputs[3].WitnessScript); // p2wsh
			Assert.NotNull(psbtWithCoins.Inputs[5].WitnessScript); // p2sh-p2wsh

			// Operation must be idempotent.
			var tmp = psbtWithCoins.Clone().AddCoins(coins);
			Assert.Equal(tmp, psbtWithCoins, ComparerInstance);

			var signedPSBTWithCoins = psbtWithCoins
				.SignWithKeys(alice);
			Assert.Empty(signedPSBTWithCoins.Inputs[0].PartialSigs); // can not sign for non segwit input without non-witness UTXO
			Assert.Empty(signedPSBTWithCoins.Inputs[2].PartialSigs); // This too.
																	 // otherwise, It will increase Partial sigs count.
			Assert.Single(signedPSBTWithCoins.Inputs[1].PartialSigs);
			Assert.Single(signedPSBTWithCoins.Inputs[3].PartialSigs);
			Assert.Single(signedPSBTWithCoins.Inputs[4].PartialSigs);
			Assert.Single(signedPSBTWithCoins.Inputs[5].PartialSigs);
			var ex = Assert.Throws<PSBTException>(() =>
				signedPSBTWithCoins.Finalize()
			);
			// Only p2wpkh and p2sh-p2wpkh will succeed.
			Assert.Equal(4, ex.Errors.GroupBy(e => e.InputIndex).Count());

			var psbtWithTXs = PSBT.FromTransaction(tx, Network.Main)
				.AddCoins(coins)
				.AddTransactions(funds);
			Assert.Null(psbtWithTXs.Inputs[0].WitnessUtxo);
			Assert.NotNull(psbtWithTXs.Inputs[0].NonWitnessUtxo);
			Assert.NotNull(psbtWithTXs.Inputs[1].WitnessUtxo);
			Assert.Null(psbtWithTXs.Inputs[2].WitnessUtxo);
			Assert.NotNull(psbtWithTXs.Inputs[2].NonWitnessUtxo);
			Assert.NotNull(psbtWithTXs.Inputs[3].WitnessUtxo);
			Assert.NotNull(psbtWithTXs.Inputs[4].WitnessUtxo);
			Assert.NotNull(psbtWithTXs.Inputs[5].WitnessUtxo);

			// Operation must be idempotent.
			tmp = psbtWithTXs.Clone()
				.AddCoins(coins)
				.AddTransactions(funds);
			Assert.Equal(psbtWithTXs, tmp, ComparerInstance);

			var clonedPSBT = psbtWithTXs.Clone();

			clonedPSBT.SignWithKeys(keys[0]);
			psbtWithTXs.SignWithKeys(keys[1], keys[2]);
			var originalClonedPSBT = clonedPSBT.Clone();
			bool useCombine = true;
		retry:
			var whollySignedPSBT = useCombine ? clonedPSBT.Combine(psbtWithTXs) : clonedPSBT.UpdateFrom(psbtWithTXs);

			// must sign only once for whole kinds of non-multisig tx.
			Assert.Single(whollySignedPSBT.Inputs[0].PartialSigs);
			Assert.Single(whollySignedPSBT.Inputs[1].PartialSigs);
			Assert.Single(whollySignedPSBT.Inputs[4].PartialSigs);

			// for multisig
			Assert.Equal(3, whollySignedPSBT.Inputs[2].PartialSigs.Count);
			Assert.Equal(3, whollySignedPSBT.Inputs[2].PartialSigs.Values.Distinct().Count());
			Assert.Equal(3, whollySignedPSBT.Inputs[3].PartialSigs.Count);
			Assert.Equal(3, whollySignedPSBT.Inputs[3].PartialSigs.Values.Distinct().Count());
			Assert.Equal(3, whollySignedPSBT.Inputs[5].PartialSigs.Count);
			Assert.Equal(3, whollySignedPSBT.Inputs[5].PartialSigs.Values.Distinct().Count());

			Assert.False(whollySignedPSBT.CanExtractTransaction());

			var finalizedPSBT = whollySignedPSBT.Finalize();
			Assert.True(finalizedPSBT.CanExtractTransaction());

			var finalTX = finalizedPSBT.ExtractTransaction();
			var result = finalTX.Check();
			Assert.Equal(TransactionCheckResult.Success, result);

			var builder = network.CreateTransactionBuilder();
			builder.AddCoins(coins).AddKeys(keys);
			if (!builder.Verify(finalTX, (Money)null, out var errors))
				throw new InvalidOperationException(errors.Aggregate(string.Empty, (a, b) => a + ";\n" + b));
			if (useCombine)
			{
				useCombine = false;
				clonedPSBT = originalClonedPSBT;
				goto retry;
			}
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void ShouldFailToSignForTestcaseInvalidForSigner()
		{
			JArray testcases = (JArray)testdata["invalidForSigners"];
			foreach (string i in testcases)
			{
				var psbt = PSBT.Parse(i, Network.Main);
				Assert.False(psbt.IsReadyToSign());
			}
		}

		[Theory]
		[InlineData(PSBTVersion.PSBTv0)]
		[InlineData(PSBTVersion.PSBTv2)]
		[Trait("UnitTest", "UnitTest")]
		public void OutputKeyPathCorrect(PSBTVersion version)
		{
			var keys = Enumerable.Range(0, 5).Select(_ => new ExtKey()).ToArray();

			var accountKey = new KeyPath("84'/0'/0'");
			var accountKeys = keys.Select(k => k.Derive(accountKey).Neuter()).ToArray();
			var depositPath = new KeyPath("0/0");
			var changePath = new KeyPath("1/0");
			var depositRedeem = PayToMultiSigTemplate.Instance.GenerateScriptPubKey(2, accountKeys.Select(k => k.Derive(depositPath).PubKey).ToArray());
			var changeRedeem = PayToMultiSigTemplate.Instance.GenerateScriptPubKey(2, accountKeys.Select(k => k.Derive(changePath).PubKey).ToArray());

			var c1 = CreateCoin(depositRedeem);

			var builder = Network.RegTest.CreateTransactionBuilder();
			builder.ShuffleOutputs = false;
			builder.AddCoins(c1);
			builder.SendEstimatedFees(new FeeRate(1.0m));
			builder.Send(BitcoinAddress.Create("bc1qeef3jecqytj8j2xnjzduf5mu9c6jsqwd4hmvyv2zw8hzpf7a47nqrws5sn", Network.Main), Money.Coins(0.2m));
			builder.SetChange(changeRedeem.WitHash.ScriptPubKey);
			var psbt = builder.BuildPSBT(false, version);
			psbt.AddScripts(changeRedeem);
			foreach (var k in accountKeys)
			{
				psbt.AddKeyPath(k, depositPath);
				psbt.AddKeyPath(k, changePath);
			}
			Assert.Empty(psbt.Outputs[0].HDKeyPaths);
			Assert.NotEmpty(psbt.Outputs[1].HDKeyPaths);
		}

		int i = 0;
		private ScriptCoin CreateCoin(Script redeem)
		{
			var outpoint = new OutPoint(uint256.Zero, i++);
			var txout = new TxOut(Money.Coins(1.0m), redeem.WitHash.ScriptPubKey);
			return new ScriptCoin(outpoint, txout, redeem);
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void ShouldCaptureExceptionInFinalization()
		{
			var keys = new Key[] { new Key(), new Key(), new Key() }.Select(k => k.GetWif(Network.RegTest)).ToArray();
			var redeem = PayToMultiSigTemplate.Instance.GenerateScriptPubKey(3, keys.Select(k => k.PubKey).ToArray());
			var network = Network.Main;
			var funds = CreateDummyFunds(network, keys, redeem);

			var tx = CreateTxToSpendFunds(funds, keys);
			var psbt = PSBT.FromTransaction(tx, Network.Main);
			var ex = Assert.Throws<PSBTException>(() => psbt.Finalize());
			Assert.Equal(6, ex.Errors.GroupBy(e => e.InputIndex).Count());
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void AddingScriptCoinShouldResultMoreInfoThanAddingSeparatelyInCaseOfP2SH()
		{
			var keys = new Key[] { new Key(), new Key(), new Key() }.Select(k => k.GetWif(Network.RegTest)).ToArray();
			var redeem = PayToMultiSigTemplate.Instance.GenerateScriptPubKey(3, keys.Select(k => k.PubKey).ToArray());
			var network = Network.Main;
			var funds = CreateDummyFunds(network, keys, redeem);

			var tx = CreateTxToSpendFunds(funds, keys);
			var psbt = PSBT.FromTransaction(tx, Network.Main);

			// case 1: Check that it will result to more info by adding ScriptCoin in case of p2sh-p2wpkh
			var coins1 = DummyFundsToCoins(funds, null, null); // without script
			var scriptCoins2 = DummyFundsToCoins(funds, null, keys[0]); // only with p2sh-p2wpkh redeem.
			var psbt1 = psbt.Clone().AddCoins(coins1);
			var psbt2 = psbt.Clone().AddCoins(scriptCoins2);
			for (int i = 0; i < 6; i++)
			{
				Output.WriteLine($"Testing {i}");
				var a = psbt1.Inputs[i];
				var e = psbt2.Inputs[i];
				// Since there are no way psbt can know p2sh-p2wpkh is actually a witness input in case we add coins and scripts separately,
				// coin will not be added to the inputs[4].
				if (i == 4) // p2sh-p2wpkh
				{
					Assert.NotEqual(a.ToBytes(), e.ToBytes());
					Assert.Null(a.RedeemScript);
					Assert.NotNull(a.WitnessUtxo);
					Assert.NotNull(e.RedeemScript);
					Assert.NotNull(e.WitnessUtxo);
				}
				// but otherwise, it will be the same.
				else
				{
					Assert.Equal(a.PrevOut, e.PrevOut);
				}
			}

			// case 2: bare p2sh and p2sh-pw2sh
			var scriptCoins3 = DummyFundsToCoins(funds, redeem, keys[0]); // with full scripts.
			var psbt3 = psbt.Clone().AddCoins(scriptCoins3);
			for (int i = 0; i < 6; i++)
			{
				Output.WriteLine($"Testing {i}");
				var a = psbt2.Inputs[i];
				var e = psbt3.Inputs[i];
				if (i == 2 || i == 5) // p2sh, p2sh-p2wsh
				{
					Assert.NotEqual<byte[]>(a.ToBytes(), e.ToBytes());
					Assert.NotNull(a.WitnessUtxo);
					Assert.Null(a.RedeemScript);
					Assert.NotNull(e.RedeemScript);
					if (i == 5) // p2sh-p2wsh
					{
						Assert.NotNull(e.WitnessUtxo);
						Assert.NotNull(e.WitnessScript);
					}
				}
				else if (i == 3) // p2wsh
				{
					Assert.NotNull(a.WitnessUtxo);
					Assert.NotNull(e.WitnessUtxo);
					Assert.Null(a.RedeemScript);
					Assert.Null(e.RedeemScript);
					Assert.Null(a.WitnessScript);
					Assert.NotNull(e.WitnessScript);
				}
				else
				{
					Assert.Equal(a.PrevOut, e.PrevOut);
				}
			}
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void ShouldPassTheLongestTestInBIP174()
		{
			JObject testcase = (JObject)testdata["final"];
			var network = Network.TestNet;
			var master = ExtKey.Parse((string)testcase["master"], network);
			var masterFP = master.PrivateKey.PubKey.GetHDFingerPrint();
			var tx = network.CreateTransaction();
			tx.Version = 2;

			var scriptPubKey1 = Script.FromBytesUnsafe(Encoders.Hex.DecodeData((string)testcase["out1"]["script"]));
			var money1 = Money.Coins((decimal)testcase["out1"]["value"]);
			var scriptPubKey2 = Script.FromBytesUnsafe(Encoders.Hex.DecodeData((string)testcase["out2"]["script"]));
			var money2 = Money.Coins((decimal)testcase["out2"]["value"]);
			tx.Outputs.Add(new TxOut(value: money1, scriptPubKey: scriptPubKey1));
			tx.Outputs.Add(new TxOut(value: money2, scriptPubKey: scriptPubKey2));
			tx.Inputs.Add(new OutPoint(uint256.Parse((string)testcase["in1"]["txid"]), (uint)testcase["in1"]["index"]));
			tx.Inputs.Add(new OutPoint(uint256.Parse((string)testcase["in2"]["txid"]), (uint)testcase["in2"]["index"]));

			var expected = PSBT.Parse((string)testcase["psbt1"], Network.Main);

			var psbt = PSBT.FromTransaction(tx, Network.Main);
			Assert.Equal(expected, psbt, ComparerInstance);

			var prevtx1 = Transaction.Parse((string)testcase["prevtx1"], network);
			var prevtx2 = Transaction.Parse((string)testcase["prevtx2"], network);
			psbt.AddTransactions(prevtx1, prevtx2);
			var redeem1 = Script.FromBytesUnsafe(Encoders.Hex.DecodeData((string)testcase["redeem1"]));
			var redeem2 = Script.FromBytesUnsafe(Encoders.Hex.DecodeData((string)testcase["redeem2"]));
			var witness_script1 = Script.FromBytesUnsafe(Encoders.Hex.DecodeData((string)testcase["witness1"]));
			psbt.AddScripts(new[] { redeem1, redeem2, witness_script1 });

			for (int i = 0; i < 6; i++)
			{
				var pk = testcase[$"pubkey{i}"];
				var pubkey = new PubKey((string)pk["hex"]);
				var path = KeyPath.Parse((string)pk["path"]);
				psbt.AddKeyPath(pubkey, new RootedKeyPath(masterFP, path));
			}

			expected = PSBT.Parse((string)testcase["psbt2"], Network.Main);
			Assert.Equal(expected, psbt, ComparerInstance);

			foreach (var psbtin in psbt.Inputs)
				psbtin.SighashType = SigHash.All;
			expected = PSBT.Parse((string)testcase["psbt3"], Network.Main);
			Assert.Equal(expected, psbt, ComparerInstance);

			psbt.AssertSanity();
			var psbtForBob = psbt.Clone();

			// path 1 ... alice
			Assert.Equal(psbt, psbtForBob, ComparerInstance);
			var aliceKey1 = master.Derive(new KeyPath((string)testcase["key7"]["path"])).PrivateKey;
			var aliceKey2 = master.Derive(new KeyPath((string)testcase["key8"]["path"])).PrivateKey;
			psbt.SignWithKeys(aliceKey1, aliceKey2);
			expected = PSBT.Parse((string)testcase["psbt4"], Network.Main);
			Assert.Equal(expected, psbt);

			// path 2 ... bob.
			var bobKey1 = master.Derive(new KeyPath((string)testcase["key9"]["path"])).PrivateKey;
			var bobKey2 = master.Derive(new KeyPath((string)testcase["key10"]["path"])).PrivateKey;
			var bobKeyhex1 = (string)testcase["key9"]["wif"];
			var bobKeyhex2 = (string)testcase["key10"]["wif"];
			Assert.Equal(bobKey1, new BitcoinSecret(bobKeyhex1, network).PrivateKey);
			Assert.Equal(bobKey2, new BitcoinSecret(bobKeyhex2, network).PrivateKey);
			psbtForBob.Settings.SigningOptions.EnforceLowR = false;
			psbtForBob.SignWithKeys(bobKey1, bobKey2);
			expected = PSBT.Parse((string)testcase["psbt5"], Network.Main);
			Assert.Equal(expected, psbtForBob);

			// merge above 2
			var combined = psbt.Combine(psbtForBob);
			expected = PSBT.Parse((string)testcase["psbtcombined"], Network.Main);
			Assert.Equal(expected, combined);

			Assert.True(combined.TryGetFee(out var fee));
			Assert.Equal(Money.Coins(0.00010000m), fee);
			Assert.True(combined.TryGetEstimatedFeeRate(out var feeRate));
			Assert.Equal(new FeeRate(21.6m).SatoshiPerByte, feeRate.SatoshiPerByte, 1);

			var finalized = psbt.Finalize();
			expected = PSBT.Parse((string)testcase["psbtfinalized"], Network.Main);
			Assert.Equal(expected, finalized);

			var finalTX = psbt.ExtractTransaction();
			var expectedTX = Transaction.Parse((string)testcase["txextracted"], network);
			AssertEx.CollectionEquals(expectedTX.ToBytes(), finalTX.ToBytes());

			Assert.True(psbt.TryGetFee(out fee));
			Assert.Equal(Money.Coins(0.00010000m), fee);
			Assert.True(psbt.TryGetEstimatedFeeRate(out feeRate));
			Assert.Equal(new FeeRate(21.6m).SatoshiPerByte, feeRate.SatoshiPerByte, 2);
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanHandleUnKnown()
		{
			var data1 = PSBT.Parse((string)testdata["psbtUnknown0"], Network.Main);
			var data2 = PSBT.Parse((string)testdata["psbtUnknown1"], Network.Main);
			data1.Combine(data2);
			var expected = PSBT.Parse((string)testdata["psbtUnknown2"], Network.Main);
			Assert.Equal(data1, expected, ComparerInstance);
		}
		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanRebaseKeypathInPSBT()
		{
			var masterExtkey = new BitcoinExtKey("tprv8ZgxMBicQKsPd9TeAdPADNnSyH9SSUUbTVeFszDE23Ki6TBB5nCefAdHkK8Fm3qMQR6sHwA56zqRmKmxnHk37JkiFzvncDqoKmPWubu7hDF", Network.TestNet);
			var masterFP = masterExtkey.GetPublicKey().GetHDFingerPrint();
			var accountExtKey = masterExtkey.Derive(new KeyPath("0'/0'/0'"));
			var accountRootedKeyPath = new KeyPath("0'/0'/0'").ToRootedKeyPath(masterExtkey);
			uint hardenedFlag = 0x80000000U;
			retry:
			Transaction funding = masterExtkey.Network.CreateTransaction();
			funding.Inputs.Add();
			funding.Outputs.Add(Money.Coins(2.0m), accountExtKey.Derive(0 | hardenedFlag).ScriptPubKey);
			funding.Outputs.Add(Money.Coins(2.0m), accountExtKey.Derive(1 | hardenedFlag).ScriptPubKey);
#if HAS_SPAN
			funding.Outputs.Add(Money.Coins(2.0m), accountExtKey.Derive(2 | hardenedFlag).GetPublicKey().GetScriptPubKey(ScriptPubKeyType.TaprootBIP86));
#endif

			Transaction tx = masterExtkey.Network.CreateTransaction();
			tx.Version = 2;
			tx.Outputs.Add(Money.Coins(1.49990000m), new Script(Encoders.Hex.DecodeData("0014d85c2b71d0060b09c9886aeb815e50991dda124d")));
			tx.Outputs.Add(Money.Coins(1.00000000m), new Script(Encoders.Hex.DecodeData("001400aea9a2e5f0f876a588df5546e8742d1d87008f")));
			tx.Inputs.Add(funding, 0);
			tx.Inputs.Add(funding, 1);
#if HAS_SPAN
			tx.Inputs.Add(funding, 2);
#endif

			var psbt = PSBT.FromTransaction(tx, Network.TestNet);
			psbt.AddTransactions(funding);
			psbt.AddKeyPath(accountExtKey, Tuple.Create(new KeyPath(0 | hardenedFlag), funding.Outputs[0].ScriptPubKey),
										   Tuple.Create(new KeyPath(1 | hardenedFlag), funding.Outputs[1].ScriptPubKey));
#if HAS_SPAN
			var tpPk = accountExtKey.Derive(2 | hardenedFlag).GetPublicKey().GetTaprootFullPubKey();
			psbt.Inputs[2].HDTaprootKeyPaths.Add(tpPk.InternalKey.AsTaprootPubKey(), new TaprootKeyPath(new(accountExtKey.GetPublicKey().GetHDFingerPrint(), new(2 | hardenedFlag))));
#endif
			Assert.Equal(new KeyPath(0 | hardenedFlag), psbt.Inputs[0].HDKeyPaths[accountExtKey.Derive(0 | hardenedFlag).GetPublicKey()].KeyPath);
			Assert.Equal(new KeyPath(1 | hardenedFlag), psbt.Inputs[1].HDKeyPaths[accountExtKey.Derive(1 | hardenedFlag).GetPublicKey()].KeyPath);
			Assert.Equal(accountExtKey.GetPublicKey().GetHDFingerPrint(), psbt.Inputs[0].HDKeyPaths[accountExtKey.Derive(0 | hardenedFlag).GetPublicKey()].MasterFingerprint);
			Assert.Equal(accountExtKey.GetPublicKey().GetHDFingerPrint(), psbt.Inputs[1].HDKeyPaths[accountExtKey.Derive(1 | hardenedFlag).GetPublicKey()].MasterFingerprint);

			var memento = psbt.Clone();
			psbt.GlobalXPubs.Add(accountExtKey.Neuter(), new RootedKeyPath(accountExtKey, new KeyPath()));
			var rebasingKeyPath = new RootedKeyPath(masterExtkey.GetPublicKey().GetHDFingerPrint(), new KeyPath("0'/0'/0'"));
			psbt.RebaseKeyPaths(accountExtKey, rebasingKeyPath);
			Assert.Equal(psbt.GlobalXPubs.Single().Value, rebasingKeyPath);
			psbt.ToString();
			psbt = PSBT.Parse(psbt.ToHex(), psbt.Network);
			Assert.Equal(psbt.GlobalXPubs.Single().Value, rebasingKeyPath);
			Assert.Equal(new KeyPath("0'/0'/0'").Derive(0 | hardenedFlag), psbt.Inputs[0].HDKeyPaths[accountExtKey.Derive(0 | hardenedFlag).GetPublicKey()].KeyPath);
			Assert.Equal(new KeyPath("0'/0'/0'").Derive(1 | hardenedFlag), psbt.Inputs[1].HDKeyPaths[accountExtKey.Derive(1 | hardenedFlag).GetPublicKey()].KeyPath);
#if HAS_SPAN
			Assert.Equal(new KeyPath("0'/0'/0'").Derive(2 | hardenedFlag), psbt.Inputs[2].HDTaprootKeyPaths[tpPk.InternalKey.AsTaprootPubKey()].RootedKeyPath.KeyPath);
#endif
			Assert.Equal(masterExtkey.GetPublicKey().GetHDFingerPrint(), psbt.Inputs[0].HDKeyPaths[accountExtKey.Derive(0 | hardenedFlag).GetPublicKey()].MasterFingerprint);
			Assert.Equal(masterExtkey.GetPublicKey().GetHDFingerPrint(), psbt.Inputs[1].HDKeyPaths[accountExtKey.Derive(1 | hardenedFlag).GetPublicKey()].MasterFingerprint);

			Assert.NotEqual(Money.Zero, psbt.GetBalance(ScriptPubKeyType.Legacy, masterExtkey));
			Assert.Equal(psbt.GetBalance(ScriptPubKeyType.Legacy, masterExtkey), psbt.GetBalance(ScriptPubKeyType.Legacy, accountExtKey, accountRootedKeyPath));
			if (hardenedFlag != 0) // If hardened, we can't get the balance from the account pubkey
			{
				Assert.Equal(Money.Zero, psbt.GetBalance(ScriptPubKeyType.Legacy, accountExtKey.Neuter(), accountRootedKeyPath));
			}
			else
			{
				Assert.Equal(psbt.GetBalance(ScriptPubKeyType.Legacy, masterExtkey), psbt.GetBalance(ScriptPubKeyType.Legacy, accountExtKey.Neuter(), accountRootedKeyPath));
			}
			Assert.Equal(Money.Zero, psbt.GetBalance(ScriptPubKeyType.Legacy, masterExtkey.Derive(new KeyPath("0'/0'/1'")), new KeyPath("0'/0'/1'").ToRootedKeyPath(masterFP)));
			Assert.Equal(Money.Zero, psbt.GetBalance(ScriptPubKeyType.Legacy, masterExtkey.Neuter())); // Can't derive!
			if (hardenedFlag != 0)
			{
				hardenedFlag = 0;
				goto retry;
			}
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanFollowBIPExample()
		{
			var extkey = new BitcoinExtKey("tprv8ZgxMBicQKsPd9TeAdPADNnSyH9SSUUbTVeFszDE23Ki6TBB5nCefAdHkK8Fm3qMQR6sHwA56zqRmKmxnHk37JkiFzvncDqoKmPWubu7hDF", Network.TestNet);
			// A creator creating a PSBT for a transaction which creates the following outputs:
			Transaction tx = extkey.Network.CreateTransaction();
			tx.Version = 2;
			tx.Outputs.Add(Money.Coins(1.49990000m), new Script(Encoders.Hex.DecodeData("0014d85c2b71d0060b09c9886aeb815e50991dda124d")));
			tx.Outputs.Add(Money.Coins(1.00000000m), new Script(Encoders.Hex.DecodeData("001400aea9a2e5f0f876a588df5546e8742d1d87008f")));
			// and spends the following inputs:
			tx.Inputs.Add(OutPoint.Parse("75ddabb27b8845f5247975c8a5ba7c6f336c4570708ebe230caf6db5217ae858-0"));
			tx.Inputs.Add(OutPoint.Parse("1dea7cd05979072a3578cab271c02244ea8a090bbb46aa680a65ecd027048d83-1"));
			var actualPsbt = PSBT.FromTransaction(tx, Network.Main);
			// must create this PSBT:
			var expectedPsbt = PSBT.Parse("70736274ff01009a020000000258e87a21b56daf0c23be8e7070456c336f7cbaa5c8757924f545887bb2abdd750000000000ffffffff838d0427d0ec650a68aa46bb0b098aea4422c071b2ca78352a077959d07cea1d0100000000ffffffff0270aaf00800000000160014d85c2b71d0060b09c9886aeb815e50991dda124d00e1f5050000000016001400aea9a2e5f0f876a588df5546e8742d1d87008f000000000000000000", extkey.Network);
			Assert.Equal(expectedPsbt, actualPsbt);

			// Given the above PSBT, an updater with only the following:
			// Previous Transactions:
			actualPsbt.AddTransactions(
				Transaction.Parse("0200000000010158e87a21b56daf0c23be8e7070456c336f7cbaa5c8757924f545887bb2abdd7501000000171600145f275f436b09a8cc9a2eb2a2f528485c68a56323feffffff02d8231f1b0100000017a914aed962d6654f9a2b36608eb9d64d2b260db4f1118700c2eb0b0000000017a914b7f5faf40e3d40a5a459b1db3535f2b72fa921e88702483045022100a22edcc6e5bc511af4cc4ae0de0fcd75c7e04d8c1c3a8aa9d820ed4b967384ec02200642963597b9b1bc22c75e9f3e117284a962188bf5e8a74c895089046a20ad770121035509a48eb623e10aace8bfd0212fdb8a8e5af3c94b0b133b95e114cab89e4f7965000000", Network.Main),
				Transaction.Parse("0200000001aad73931018bd25f84ae400b68848be09db706eac2ac18298babee71ab656f8b0000000048473044022058f6fc7c6a33e1b31548d481c826c015bd30135aad42cd67790dab66d2ad243b02204a1ced2604c6735b6393e5b41691dd78b00f0c5942fb9f751856faa938157dba01feffffff0280f0fa020000000017a9140fb9463421696b82c833af241c78c17ddbde493487d0f20a270100000017a91429ca74f8a08f81999428185c97b5d852e4063f618765000000", Network.Main)
				);
			// Scripts
			actualPsbt.AddScripts(
				new Script(Encoders.Hex.DecodeData("5221029583bf39ae0a609747ad199addd634fa6108559d6c5cd39b4c2183f1ab96e07f2102dab61ff49a14db6a7d02b0cd1fbb78fc4b18312b5b4e54dae4dba2fbfef536d752ae")),
				new Script(Encoders.Hex.DecodeData("00208c2353173743b595dfb4a07b72ba8e42e3797da74e87fe7d9d7497e3b2028903")),
				new Script(Encoders.Hex.DecodeData("522103089dc10c7ac6db54f91329af617333db388cead0c231f723379d1b99030b02dc21023add904f3d6dcf59ddb906b0dee23529b7ffb9ed50e5e86151926860221f0e7352ae")));
			// Public Keys
			actualPsbt.AddKeyPath(extkey, new KeyPath("m/0'/0'/0'"),
										  new KeyPath("m/0'/0'/1'"),
										  new KeyPath("m/0'/0'/2'"),
										  new KeyPath("m/0'/0'/3'"),
										  new KeyPath("m/0'/0'/4'"),
										  new KeyPath("m/0'/0'/5'"));

			// Must create this PSBT:
			expectedPsbt = PSBT.Parse("70736274ff01009a020000000258e87a21b56daf0c23be8e7070456c336f7cbaa5c8757924f545887bb2abdd750000000000ffffffff838d0427d0ec650a68aa46bb0b098aea4422c071b2ca78352a077959d07cea1d0100000000ffffffff0270aaf00800000000160014d85c2b71d0060b09c9886aeb815e50991dda124d00e1f5050000000016001400aea9a2e5f0f876a588df5546e8742d1d87008f00000000000100bb0200000001aad73931018bd25f84ae400b68848be09db706eac2ac18298babee71ab656f8b0000000048473044022058f6fc7c6a33e1b31548d481c826c015bd30135aad42cd67790dab66d2ad243b02204a1ced2604c6735b6393e5b41691dd78b00f0c5942fb9f751856faa938157dba01feffffff0280f0fa020000000017a9140fb9463421696b82c833af241c78c17ddbde493487d0f20a270100000017a91429ca74f8a08f81999428185c97b5d852e4063f6187650000000104475221029583bf39ae0a609747ad199addd634fa6108559d6c5cd39b4c2183f1ab96e07f2102dab61ff49a14db6a7d02b0cd1fbb78fc4b18312b5b4e54dae4dba2fbfef536d752ae2206029583bf39ae0a609747ad199addd634fa6108559d6c5cd39b4c2183f1ab96e07f10d90c6a4f000000800000008000000080220602dab61ff49a14db6a7d02b0cd1fbb78fc4b18312b5b4e54dae4dba2fbfef536d710d90c6a4f0000008000000080010000800001012000c2eb0b0000000017a914b7f5faf40e3d40a5a459b1db3535f2b72fa921e88701042200208c2353173743b595dfb4a07b72ba8e42e3797da74e87fe7d9d7497e3b2028903010547522103089dc10c7ac6db54f91329af617333db388cead0c231f723379d1b99030b02dc21023add904f3d6dcf59ddb906b0dee23529b7ffb9ed50e5e86151926860221f0e7352ae2206023add904f3d6dcf59ddb906b0dee23529b7ffb9ed50e5e86151926860221f0e7310d90c6a4f000000800000008003000080220603089dc10c7ac6db54f91329af617333db388cead0c231f723379d1b99030b02dc10d90c6a4f00000080000000800200008000220203a9a4c37f5996d3aa25dbac6b570af0650394492942460b354753ed9eeca5877110d90c6a4f000000800000008004000080002202027f6399757d2eff55a136ad02c684b1838b6556e5f1b6b34282a94b6b5005109610d90c6a4f00000080000000800500008000", extkey.Network);
			Assert.Equal(expectedPsbt, actualPsbt);

			// An updater which adds SIGHASH_ALL to the above PSBT must create this PSBT:
			foreach (var input in actualPsbt.Inputs)
				input.SighashType = SigHash.All;
			expectedPsbt = PSBT.Parse("70736274ff01009a020000000258e87a21b56daf0c23be8e7070456c336f7cbaa5c8757924f545887bb2abdd750000000000ffffffff838d0427d0ec650a68aa46bb0b098aea4422c071b2ca78352a077959d07cea1d0100000000ffffffff0270aaf00800000000160014d85c2b71d0060b09c9886aeb815e50991dda124d00e1f5050000000016001400aea9a2e5f0f876a588df5546e8742d1d87008f00000000000100bb0200000001aad73931018bd25f84ae400b68848be09db706eac2ac18298babee71ab656f8b0000000048473044022058f6fc7c6a33e1b31548d481c826c015bd30135aad42cd67790dab66d2ad243b02204a1ced2604c6735b6393e5b41691dd78b00f0c5942fb9f751856faa938157dba01feffffff0280f0fa020000000017a9140fb9463421696b82c833af241c78c17ddbde493487d0f20a270100000017a91429ca74f8a08f81999428185c97b5d852e4063f618765000000010304010000000104475221029583bf39ae0a609747ad199addd634fa6108559d6c5cd39b4c2183f1ab96e07f2102dab61ff49a14db6a7d02b0cd1fbb78fc4b18312b5b4e54dae4dba2fbfef536d752ae2206029583bf39ae0a609747ad199addd634fa6108559d6c5cd39b4c2183f1ab96e07f10d90c6a4f000000800000008000000080220602dab61ff49a14db6a7d02b0cd1fbb78fc4b18312b5b4e54dae4dba2fbfef536d710d90c6a4f0000008000000080010000800001012000c2eb0b0000000017a914b7f5faf40e3d40a5a459b1db3535f2b72fa921e8870103040100000001042200208c2353173743b595dfb4a07b72ba8e42e3797da74e87fe7d9d7497e3b2028903010547522103089dc10c7ac6db54f91329af617333db388cead0c231f723379d1b99030b02dc21023add904f3d6dcf59ddb906b0dee23529b7ffb9ed50e5e86151926860221f0e7352ae2206023add904f3d6dcf59ddb906b0dee23529b7ffb9ed50e5e86151926860221f0e7310d90c6a4f000000800000008003000080220603089dc10c7ac6db54f91329af617333db388cead0c231f723379d1b99030b02dc10d90c6a4f00000080000000800200008000220203a9a4c37f5996d3aa25dbac6b570af0650394492942460b354753ed9eeca5877110d90c6a4f000000800000008004000080002202027f6399757d2eff55a136ad02c684b1838b6556e5f1b6b34282a94b6b5005109610d90c6a4f00000080000000800500008000", extkey.Network);
			Assert.Equal(expectedPsbt, actualPsbt);

			actualPsbt.Settings.SigningOptions.EnforceLowR = false;
			expectedPsbt = PSBT.Parse("70736274ff01009a020000000258e87a21b56daf0c23be8e7070456c336f7cbaa5c8757924f545887bb2abdd750000000000ffffffff838d0427d0ec650a68aa46bb0b098aea4422c071b2ca78352a077959d07cea1d0100000000ffffffff0270aaf00800000000160014d85c2b71d0060b09c9886aeb815e50991dda124d00e1f5050000000016001400aea9a2e5f0f876a588df5546e8742d1d87008f00000000000100bb0200000001aad73931018bd25f84ae400b68848be09db706eac2ac18298babee71ab656f8b0000000048473044022058f6fc7c6a33e1b31548d481c826c015bd30135aad42cd67790dab66d2ad243b02204a1ced2604c6735b6393e5b41691dd78b00f0c5942fb9f751856faa938157dba01feffffff0280f0fa020000000017a9140fb9463421696b82c833af241c78c17ddbde493487d0f20a270100000017a91429ca74f8a08f81999428185c97b5d852e4063f6187650000002202029583bf39ae0a609747ad199addd634fa6108559d6c5cd39b4c2183f1ab96e07f473044022074018ad4180097b873323c0015720b3684cc8123891048e7dbcd9b55ad679c99022073d369b740e3eb53dcefa33823c8070514ca55a7dd9544f157c167913261118c01010304010000000104475221029583bf39ae0a609747ad199addd634fa6108559d6c5cd39b4c2183f1ab96e07f2102dab61ff49a14db6a7d02b0cd1fbb78fc4b18312b5b4e54dae4dba2fbfef536d752ae2206029583bf39ae0a609747ad199addd634fa6108559d6c5cd39b4c2183f1ab96e07f10d90c6a4f000000800000008000000080220602dab61ff49a14db6a7d02b0cd1fbb78fc4b18312b5b4e54dae4dba2fbfef536d710d90c6a4f0000008000000080010000800001012000c2eb0b0000000017a914b7f5faf40e3d40a5a459b1db3535f2b72fa921e887220203089dc10c7ac6db54f91329af617333db388cead0c231f723379d1b99030b02dc473044022062eb7a556107a7c73f45ac4ab5a1dddf6f7075fb1275969a7f383efff784bcb202200c05dbb7470dbf2f08557dd356c7325c1ed30913e996cd3840945db12228da5f010103040100000001042200208c2353173743b595dfb4a07b72ba8e42e3797da74e87fe7d9d7497e3b2028903010547522103089dc10c7ac6db54f91329af617333db388cead0c231f723379d1b99030b02dc21023add904f3d6dcf59ddb906b0dee23529b7ffb9ed50e5e86151926860221f0e7352ae2206023add904f3d6dcf59ddb906b0dee23529b7ffb9ed50e5e86151926860221f0e7310d90c6a4f000000800000008003000080220603089dc10c7ac6db54f91329af617333db388cead0c231f723379d1b99030b02dc10d90c6a4f00000080000000800200008000220203a9a4c37f5996d3aa25dbac6b570af0650394492942460b354753ed9eeca5877110d90c6a4f000000800000008004000080002202027f6399757d2eff55a136ad02c684b1838b6556e5f1b6b34282a94b6b5005109610d90c6a4f00000080000000800500008000", extkey.Network);
			var tmp = actualPsbt.Clone();
			// Given the above updated PSBT, a signer that supports SIGHASH_ALL for P2PKH and P2WPKH spends and uses RFC6979 for nonce generation and has the following keys:
			actualPsbt.SignWithKeys(extkey.Derive(new KeyPath("m/0'/0'/0'")), extkey.Derive(new KeyPath("m/0'/0'/2'")));
			Assert.Equal(expectedPsbt, actualPsbt);

			actualPsbt = tmp.Clone();
			actualPsbt.SignWithKeys(new BitcoinSecret("cP53pDbR5WtAD8dYAW9hhTjuvvTVaEiQBdrz9XPrgLBeRFiyCbQr", Network.TestNet));
			actualPsbt.SignWithKeys(new BitcoinSecret("cR6SXDoyfQrcp4piaiHE97Rsgta9mNhGTen9XeonVgwsh4iSgw6d", Network.TestNet));
			var part1 = actualPsbt;
			Assert.Equal(expectedPsbt, actualPsbt);

			actualPsbt = tmp.Clone();
			// Given the above updated PSBT, a signer with the following keys:
			expectedPsbt = PSBT.Parse("70736274ff01009a020000000258e87a21b56daf0c23be8e7070456c336f7cbaa5c8757924f545887bb2abdd750000000000ffffffff838d0427d0ec650a68aa46bb0b098aea4422c071b2ca78352a077959d07cea1d0100000000ffffffff0270aaf00800000000160014d85c2b71d0060b09c9886aeb815e50991dda124d00e1f5050000000016001400aea9a2e5f0f876a588df5546e8742d1d87008f00000000000100bb0200000001aad73931018bd25f84ae400b68848be09db706eac2ac18298babee71ab656f8b0000000048473044022058f6fc7c6a33e1b31548d481c826c015bd30135aad42cd67790dab66d2ad243b02204a1ced2604c6735b6393e5b41691dd78b00f0c5942fb9f751856faa938157dba01feffffff0280f0fa020000000017a9140fb9463421696b82c833af241c78c17ddbde493487d0f20a270100000017a91429ca74f8a08f81999428185c97b5d852e4063f618765000000220202dab61ff49a14db6a7d02b0cd1fbb78fc4b18312b5b4e54dae4dba2fbfef536d7483045022100f61038b308dc1da865a34852746f015772934208c6d24454393cd99bdf2217770220056e675a675a6d0a02b85b14e5e29074d8a25a9b5760bea2816f661910a006ea01010304010000000104475221029583bf39ae0a609747ad199addd634fa6108559d6c5cd39b4c2183f1ab96e07f2102dab61ff49a14db6a7d02b0cd1fbb78fc4b18312b5b4e54dae4dba2fbfef536d752ae2206029583bf39ae0a609747ad199addd634fa6108559d6c5cd39b4c2183f1ab96e07f10d90c6a4f000000800000008000000080220602dab61ff49a14db6a7d02b0cd1fbb78fc4b18312b5b4e54dae4dba2fbfef536d710d90c6a4f0000008000000080010000800001012000c2eb0b0000000017a914b7f5faf40e3d40a5a459b1db3535f2b72fa921e8872202023add904f3d6dcf59ddb906b0dee23529b7ffb9ed50e5e86151926860221f0e73473044022065f45ba5998b59a27ffe1a7bed016af1f1f90d54b3aa8f7450aa5f56a25103bd02207f724703ad1edb96680b284b56d4ffcb88f7fb759eabbe08aa30f29b851383d2010103040100000001042200208c2353173743b595dfb4a07b72ba8e42e3797da74e87fe7d9d7497e3b2028903010547522103089dc10c7ac6db54f91329af617333db388cead0c231f723379d1b99030b02dc21023add904f3d6dcf59ddb906b0dee23529b7ffb9ed50e5e86151926860221f0e7352ae2206023add904f3d6dcf59ddb906b0dee23529b7ffb9ed50e5e86151926860221f0e7310d90c6a4f000000800000008003000080220603089dc10c7ac6db54f91329af617333db388cead0c231f723379d1b99030b02dc10d90c6a4f00000080000000800200008000220203a9a4c37f5996d3aa25dbac6b570af0650394492942460b354753ed9eeca5877110d90c6a4f000000800000008004000080002202027f6399757d2eff55a136ad02c684b1838b6556e5f1b6b34282a94b6b5005109610d90c6a4f00000080000000800500008000", extkey.Network);
			actualPsbt.SignWithKeys(new BitcoinSecret("cT7J9YpCwY3AVRFSjN6ukeEeWY6mhpbJPxRaDaP5QTdygQRxP9Au", Network.TestNet));
			actualPsbt.SignWithKeys(new BitcoinSecret("cNBc3SWUip9PPm1GjRoLEJT6T41iNzCYtD7qro84FMnM5zEqeJsE", Network.TestNet));
			var part2 = actualPsbt;
			Assert.Equal(expectedPsbt, actualPsbt);

			// Given both of the above PSBTs, a combiner must create this PSBT:
			expectedPsbt = PSBT.Parse("70736274ff01009a020000000258e87a21b56daf0c23be8e7070456c336f7cbaa5c8757924f545887bb2abdd750000000000ffffffff838d0427d0ec650a68aa46bb0b098aea4422c071b2ca78352a077959d07cea1d0100000000ffffffff0270aaf00800000000160014d85c2b71d0060b09c9886aeb815e50991dda124d00e1f5050000000016001400aea9a2e5f0f876a588df5546e8742d1d87008f00000000000100bb0200000001aad73931018bd25f84ae400b68848be09db706eac2ac18298babee71ab656f8b0000000048473044022058f6fc7c6a33e1b31548d481c826c015bd30135aad42cd67790dab66d2ad243b02204a1ced2604c6735b6393e5b41691dd78b00f0c5942fb9f751856faa938157dba01feffffff0280f0fa020000000017a9140fb9463421696b82c833af241c78c17ddbde493487d0f20a270100000017a91429ca74f8a08f81999428185c97b5d852e4063f6187650000002202029583bf39ae0a609747ad199addd634fa6108559d6c5cd39b4c2183f1ab96e07f473044022074018ad4180097b873323c0015720b3684cc8123891048e7dbcd9b55ad679c99022073d369b740e3eb53dcefa33823c8070514ca55a7dd9544f157c167913261118c01220202dab61ff49a14db6a7d02b0cd1fbb78fc4b18312b5b4e54dae4dba2fbfef536d7483045022100f61038b308dc1da865a34852746f015772934208c6d24454393cd99bdf2217770220056e675a675a6d0a02b85b14e5e29074d8a25a9b5760bea2816f661910a006ea01010304010000000104475221029583bf39ae0a609747ad199addd634fa6108559d6c5cd39b4c2183f1ab96e07f2102dab61ff49a14db6a7d02b0cd1fbb78fc4b18312b5b4e54dae4dba2fbfef536d752ae2206029583bf39ae0a609747ad199addd634fa6108559d6c5cd39b4c2183f1ab96e07f10d90c6a4f000000800000008000000080220602dab61ff49a14db6a7d02b0cd1fbb78fc4b18312b5b4e54dae4dba2fbfef536d710d90c6a4f0000008000000080010000800001012000c2eb0b0000000017a914b7f5faf40e3d40a5a459b1db3535f2b72fa921e887220203089dc10c7ac6db54f91329af617333db388cead0c231f723379d1b99030b02dc473044022062eb7a556107a7c73f45ac4ab5a1dddf6f7075fb1275969a7f383efff784bcb202200c05dbb7470dbf2f08557dd356c7325c1ed30913e996cd3840945db12228da5f012202023add904f3d6dcf59ddb906b0dee23529b7ffb9ed50e5e86151926860221f0e73473044022065f45ba5998b59a27ffe1a7bed016af1f1f90d54b3aa8f7450aa5f56a25103bd02207f724703ad1edb96680b284b56d4ffcb88f7fb759eabbe08aa30f29b851383d2010103040100000001042200208c2353173743b595dfb4a07b72ba8e42e3797da74e87fe7d9d7497e3b2028903010547522103089dc10c7ac6db54f91329af617333db388cead0c231f723379d1b99030b02dc21023add904f3d6dcf59ddb906b0dee23529b7ffb9ed50e5e86151926860221f0e7352ae2206023add904f3d6dcf59ddb906b0dee23529b7ffb9ed50e5e86151926860221f0e7310d90c6a4f000000800000008003000080220603089dc10c7ac6db54f91329af617333db388cead0c231f723379d1b99030b02dc10d90c6a4f00000080000000800200008000220203a9a4c37f5996d3aa25dbac6b570af0650394492942460b354753ed9eeca5877110d90c6a4f000000800000008004000080002202027f6399757d2eff55a136ad02c684b1838b6556e5f1b6b34282a94b6b5005109610d90c6a4f00000080000000800500008000", extkey.Network);
			actualPsbt = part1.Combine(part2);
			Assert.Equal(expectedPsbt, actualPsbt);

			// Given the above PSBT, an input finalizer must create this PSBT:
			expectedPsbt = PSBT.Parse("70736274ff01009a020000000258e87a21b56daf0c23be8e7070456c336f7cbaa5c8757924f545887bb2abdd750000000000ffffffff838d0427d0ec650a68aa46bb0b098aea4422c071b2ca78352a077959d07cea1d0100000000ffffffff0270aaf00800000000160014d85c2b71d0060b09c9886aeb815e50991dda124d00e1f5050000000016001400aea9a2e5f0f876a588df5546e8742d1d87008f00000000000100bb0200000001aad73931018bd25f84ae400b68848be09db706eac2ac18298babee71ab656f8b0000000048473044022058f6fc7c6a33e1b31548d481c826c015bd30135aad42cd67790dab66d2ad243b02204a1ced2604c6735b6393e5b41691dd78b00f0c5942fb9f751856faa938157dba01feffffff0280f0fa020000000017a9140fb9463421696b82c833af241c78c17ddbde493487d0f20a270100000017a91429ca74f8a08f81999428185c97b5d852e4063f6187650000000107da00473044022074018ad4180097b873323c0015720b3684cc8123891048e7dbcd9b55ad679c99022073d369b740e3eb53dcefa33823c8070514ca55a7dd9544f157c167913261118c01483045022100f61038b308dc1da865a34852746f015772934208c6d24454393cd99bdf2217770220056e675a675a6d0a02b85b14e5e29074d8a25a9b5760bea2816f661910a006ea01475221029583bf39ae0a609747ad199addd634fa6108559d6c5cd39b4c2183f1ab96e07f2102dab61ff49a14db6a7d02b0cd1fbb78fc4b18312b5b4e54dae4dba2fbfef536d752ae0001012000c2eb0b0000000017a914b7f5faf40e3d40a5a459b1db3535f2b72fa921e8870107232200208c2353173743b595dfb4a07b72ba8e42e3797da74e87fe7d9d7497e3b20289030108da0400473044022062eb7a556107a7c73f45ac4ab5a1dddf6f7075fb1275969a7f383efff784bcb202200c05dbb7470dbf2f08557dd356c7325c1ed30913e996cd3840945db12228da5f01473044022065f45ba5998b59a27ffe1a7bed016af1f1f90d54b3aa8f7450aa5f56a25103bd02207f724703ad1edb96680b284b56d4ffcb88f7fb759eabbe08aa30f29b851383d20147522103089dc10c7ac6db54f91329af617333db388cead0c231f723379d1b99030b02dc21023add904f3d6dcf59ddb906b0dee23529b7ffb9ed50e5e86151926860221f0e7352ae00220203a9a4c37f5996d3aa25dbac6b570af0650394492942460b354753ed9eeca5877110d90c6a4f000000800000008004000080002202027f6399757d2eff55a136ad02c684b1838b6556e5f1b6b34282a94b6b5005109610d90c6a4f00000080000000800500008000", extkey.Network);
			actualPsbt.Finalize();
			Assert.Equal(expectedPsbt, actualPsbt);

			// Given the above PSBT, a transaction extractor must create this Bitcoin transaction:
			var expectedTx = Transaction.Parse("0200000000010258e87a21b56daf0c23be8e7070456c336f7cbaa5c8757924f545887bb2abdd7500000000da00473044022074018ad4180097b873323c0015720b3684cc8123891048e7dbcd9b55ad679c99022073d369b740e3eb53dcefa33823c8070514ca55a7dd9544f157c167913261118c01483045022100f61038b308dc1da865a34852746f015772934208c6d24454393cd99bdf2217770220056e675a675a6d0a02b85b14e5e29074d8a25a9b5760bea2816f661910a006ea01475221029583bf39ae0a609747ad199addd634fa6108559d6c5cd39b4c2183f1ab96e07f2102dab61ff49a14db6a7d02b0cd1fbb78fc4b18312b5b4e54dae4dba2fbfef536d752aeffffffff838d0427d0ec650a68aa46bb0b098aea4422c071b2ca78352a077959d07cea1d01000000232200208c2353173743b595dfb4a07b72ba8e42e3797da74e87fe7d9d7497e3b2028903ffffffff0270aaf00800000000160014d85c2b71d0060b09c9886aeb815e50991dda124d00e1f5050000000016001400aea9a2e5f0f876a588df5546e8742d1d87008f000400473044022062eb7a556107a7c73f45ac4ab5a1dddf6f7075fb1275969a7f383efff784bcb202200c05dbb7470dbf2f08557dd356c7325c1ed30913e996cd3840945db12228da5f01473044022065f45ba5998b59a27ffe1a7bed016af1f1f90d54b3aa8f7450aa5f56a25103bd02207f724703ad1edb96680b284b56d4ffcb88f7fb759eabbe08aa30f29b851383d20147522103089dc10c7ac6db54f91329af617333db388cead0c231f723379d1b99030b02dc21023add904f3d6dcf59ddb906b0dee23529b7ffb9ed50e5e86151926860221f0e7352ae00000000", extkey.Network);
			Assert.True(actualPsbt.CanExtractTransaction());
			var actualTx = actualPsbt.ExtractTransaction().ToHex();
			Assert.Equal(expectedTx.ToHex(), actualTx);

			// Given these two PSBTs with unknown key-value pairs:
			var psbt1 = PSBT.Parse("70736274ff01003f0200000001ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff0000000000ffffffff010000000000000000036a0100000000000a0f0102030405060708090f0102030405060708090a0b0c0d0e0f000a0f0102030405060708090f0102030405060708090a0b0c0d0e0f000a0f0102030405060708090f0102030405060708090a0b0c0d0e0f00", extkey.Network);
			var psbt2 = PSBT.Parse("70736274ff01003f0200000001ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff0000000000ffffffff010000000000000000036a0100000000000a0f0102030405060708100f0102030405060708090a0b0c0d0e0f000a0f0102030405060708100f0102030405060708090a0b0c0d0e0f000a0f0102030405060708100f0102030405060708090a0b0c0d0e0f00", extkey.Network);
			// A combiner which orders keys lexicographically must produce the following PSBT:
			expectedPsbt = PSBT.Parse("70736274ff01003f0200000001ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff0000000000ffffffff010000000000000000036a0100000000000a0f0102030405060708090f0102030405060708090a0b0c0d0e0f0a0f0102030405060708100f0102030405060708090a0b0c0d0e0f000a0f0102030405060708090f0102030405060708090a0b0c0d0e0f0a0f0102030405060708100f0102030405060708090a0b0c0d0e0f000a0f0102030405060708090f0102030405060708090a0b0c0d0e0f0a0f0102030405060708100f0102030405060708090a0b0c0d0e0f00", extkey.Network);
			actualPsbt = psbt1.Combine(psbt2);
			Assert.Equal(expectedPsbt, actualPsbt);
		}

		static internal ICoin[] DummyFundsToCoins(IEnumerable<Transaction> txs, Script redeem, BitcoinSecret key)
		{
			var barecoins = txs.SelectMany(tx => tx.Outputs.AsCoins()).ToArray();
			var coins = new ICoin[barecoins.Length];
			coins[0] = barecoins[0];
			coins[1] = barecoins[1];
			coins[2] = redeem != null ? new ScriptCoin(barecoins[2], redeem) : barecoins[2]; // p2sh
			coins[3] = redeem != null ? new ScriptCoin(barecoins[3], redeem) : barecoins[3]; // p2wsh
			coins[4] = key != null ? new ScriptCoin(barecoins[4], key.PubKey.WitHash.ScriptPubKey) : barecoins[4]; // p2sh-p2wpkh
			coins[5] = redeem != null ? new ScriptCoin(barecoins[5], redeem) : barecoins[5]; // p2sh-p2wsh
			return coins;
		}

		static internal Transaction CreateTxToSpendFunds(
				Transaction[] funds,
				BitcoinSecret[] keys)
		{
			var tx = Network.Main.CreateTransaction();
			tx.Inputs.Add(new OutPoint(funds[0].GetHash(), 0)); // p2pkh
			tx.Inputs.Add(new OutPoint(funds[0].GetHash(), 1)); // p2wpkh
			tx.Inputs.Add(new OutPoint(funds[1].GetHash(), 0)); // p2sh
			tx.Inputs.Add(new OutPoint(funds[2].GetHash(), 0)); // p2wsh
			tx.Inputs.Add(new OutPoint(funds[3].GetHash(), 0)); // p2sh-p2wpkh
			tx.Inputs.Add(new OutPoint(funds[4].GetHash(), 0)); // p2sh-p2wsh

			var dummyOut = new TxOut(Money.Coins(0.599m), keys[0].PrivateKey);
			tx.Outputs.Add(dummyOut);
			return tx;
		}

		static internal Transaction[] CreateDummyFunds(Network network, BitcoinSecret[] keyForOutput, Script redeem)
		{
			// 1. p2pkh and p2wpkh
			var tx1 = network.CreateTransaction();
			tx1.Inputs.Add(TxIn.CreateCoinbase(200));
			tx1.Outputs.Add(new TxOut(Money.Coins(0.1m), keyForOutput[0].PubKey.Hash));
			tx1.Outputs.Add(new TxOut(Money.Coins(0.1m), keyForOutput[0].PubKey.WitHash));

			// 2. p2sh-multisig
			var tx2 = network.CreateTransaction();
			tx2.Inputs.Add(TxIn.CreateCoinbase(200));
			tx2.Outputs.Add(new TxOut(Money.Coins(0.1m), redeem.Hash));

			// 3. p2wsh
			var tx3 = network.CreateTransaction();
			tx3.Inputs.Add(TxIn.CreateCoinbase(200));
			tx3.Outputs.Add(new TxOut(Money.Coins(0.1m), redeem.WitHash));

			// 4. p2sh-p2wpkh
			var tx4 = network.CreateTransaction();
			tx4.Inputs.Add(TxIn.CreateCoinbase(200));
			tx4.Outputs.Add(new TxOut(Money.Coins(0.1m), keyForOutput[0].PubKey.WitHash.ScriptPubKey.Hash));

			// 5. p2sh-p2wsh
			var tx5 = network.CreateTransaction();
			tx5.Inputs.Add(TxIn.CreateCoinbase(200));
			tx5.Outputs.Add(new TxOut(Money.Coins(0.1m), redeem.WitHash.ScriptPubKey.Hash.ScriptPubKey));
			return new Transaction[] { tx1, tx2, tx3, tx4, tx5 };
		}

	}
}
