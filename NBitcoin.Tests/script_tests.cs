using NBitcoin.Crypto;
using NBitcoin.DataEncoders;
using NBitcoin.Protocol;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using Newtonsoft.Json.Linq;
using System.Net.Http;
using System.IO.Compression;
using Xunit.Abstractions;

namespace NBitcoin.Tests
{
	public class script_tests
	{
		ITestOutputHelper Log;
		public script_tests(ITestOutputHelper outputHelper)
		{
			Log = outputHelper;
		}
		static Dictionary<string, OpcodeType> mapOpNames = new Dictionary<string, OpcodeType>();
		public static Script ParseScript(string s)
		{
			MemoryStream result = new MemoryStream();
			if (mapOpNames.Count == 0)
			{
				mapOpNames = new Dictionary<string, OpcodeType>(Op._OpcodeByName);
				foreach (var kv in mapOpNames.ToArray())
				{
					if (kv.Key.StartsWith("OP_", StringComparison.Ordinal))
					{
						var name = kv.Key.Substring(3, kv.Key.Length - 3);
						mapOpNames.AddOrReplace(name, kv.Value);
					}
				}
			}

			var words = s.Split(' ', '\t', '\n');

			foreach (string w in words)
			{
				if (w == "")
					continue;
				if (w.All(l => l.IsDigit()) ||
					(w.StartsWith("-") && w.Substring(1).All(l => l.IsDigit())))
				{

					// Number
					long n = long.Parse(w);
					Op.GetPushOp(n).WriteTo(result);
				}
				else if (w.StartsWith("0x") && HexEncoder.IsWellFormed(w.Substring(2)))
				{
					// Raw hex data, inserted NOT pushed onto stack:
					var raw = Encoders.Hex.DecodeData(w.Substring(2));
					result.Write(raw, 0, raw.Length);
				}
				else if (w.Length >= 2 && w.StartsWith("'") && w.EndsWith("'"))
				{
					// Single-quoted string, pushed as data. NOTE: this is poor-man's
					// parsing, spaces/tabs/newlines in single-quoted strings won't work.
					var b = TestUtils.ToBytes(w.Substring(1, w.Length - 2));
					Op.GetPushOp(b).WriteTo(result);
				}
				else if (mapOpNames.ContainsKey(w))
				{
					// opcode, e.g. OP_ADD or ADD:
					result.WriteByte((byte)mapOpNames[w]);
				}
				else
				{
					Assert.Fail("Invalid test");
					return null;
				}
			}

			return new Script(result.ToArray());
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanParseNOPs()
		{
			new Script("OP_NOP1 OP_NOP2 OP_NOP3 OP_NOP4 OP_NOP5 OP_NOP6 OP_NOP7 OP_NOP8 OP_NOP9");
		}

		[Theory]
		[Trait("UnitTest", "UnitTest")]
		[InlineData("OP_NOP1 OP_1", ScriptVerify.Consensus, ScriptError.OK)]
		[InlineData("-1 OP_NOP1 OP_DROP OP_1", ScriptVerify.Consensus, ScriptError.OK)]
		[InlineData("OP_1 OP_NOP1", ScriptVerify.Consensus, ScriptError.OK)]
		[InlineData("OP_0 OP_NOP1 OP_DROP OP_1", ScriptVerify.Standard, ScriptError.DiscourageUpgradableNops)]
		public void Nop1IsNotCheckLockTimeVerify(string script, ScriptVerify flags, ScriptError expectedError)
		{
			var crediting = CreateCreditingTransaction(ParseScript(script));
			var spending = CreateSpendingTransaction(WitScript.Empty, Script.Empty, crediting);
			spending.LockTime = LockTime.Zero;
			spending.Inputs[0].Sequence = 1;

			var success = spending.Inputs.FindIndexedInput(0).VerifyScript(crediting.Outputs[0], flags, out var error);

			Assert.Equal(expectedError == ScriptError.OK, success);
			Assert.Equal(expectedError, error);
		}

#if HAS_SPAN
		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void ConsensusVerifiesTaprootKeySpend()
		{
			using var key = new Key(Enumerable.Repeat((byte)1, 32).ToArray());
			var crediting = CreateCreditingTransaction(key.PubKey.GetTaprootFullPubKey().ScriptPubKey, Money.Coins(1));
			var spending = CreateSpendingTransaction(WitScript.Empty, Script.Empty, crediting);
			var spentOutput = crediting.Outputs[0];
			var precomputed = spending.PrecomputeTransactionData(new[] { spentOutput });
			var input = spending.Inputs.FindIndexedInput(0);

			Assert.False(input.VerifyScript(spentOutput, ScriptVerify.Consensus, precomputed, out var error));
			Assert.Equal(ScriptError.WitnessProgramEmpty, error);

			var hash = spending.GetSignatureHashTaproot(precomputed, new TaprootExecutionData(0));
			var signature = key.SignTaprootKeySpend(hash, TaprootSigHash.Default);
			input.WitScript = new WitScript(Op.GetPushOp(signature.ToBytes()));
			Assert.True(input.VerifyScript(spentOutput, ScriptVerify.Consensus, precomputed, out error));
			Assert.Equal(ScriptError.OK, error);

			input.WitScript = new WitScript(Op.GetPushOp(new byte[64]));
			Assert.False(input.VerifyScript(spentOutput, ScriptVerify.Consensus, precomputed, out error));
			Assert.Equal(ScriptError.SchnorrSig, error);
		}
#endif

		// Spends where NBitcoin disagreed with Bitcoin Core, found by differential fuzzing (diffuzz-btc).
		// The expected results are Bitcoin Core's (libbitcoinconsensus 26.0); btcd agrees.
		[Theory]
		[Trait("UnitTest", "UnitTest")]
		// OP_NOP1 stays a NOP; only OP_NOP2 is CHECKLOCKTIMEVERIFY.
		[InlineData("010000000100000000000000000000000000000000000000000000000000000000000000000000000000ffffffff0000000000",
			"0101b0", 0, ScriptVerify.CheckLockTimeVerify, true)]
		// FindAndDelete removes the direct push of the signature (01 02), not OP_2: OP_2 must stay in the scriptCode.
		[InlineData("0100000001c188aa82f268fcf08ba18950f263654a3ea6931dabc8bf3ed1d4d42aaed74cba000000004b0052483045022100940378576e069aca261a6b26fb38344e4497ca6751bb10905c76bb689f4222b002204833806b014c26fd801727b792b1260003c55710f87c5adbd7a9cb57446dbc9801ffffffff0101000000000000002321037c615d761e71d38903609bf4f46847266edc2fb37532047d747ba47eaae5ffe1ac00000000",
			"5221037c615d761e71d38903609bf4f46847266edc2fb37532047d747ba47eaae5ffe12102edc823cd634f2c4033d94f5755207cb6b60c4b1f1f056ad7471c47de5f2e4d5052ae91", 0, ScriptVerify.DerSig, false)]
		// Without DERSIG, the last byte is the hash type and is removed before parsing: a DER signature with no hash type byte fails.
		[InlineData("0200000000010321dec84fd55589cb0fe35af0dbbce2e6c375efb7882fefb9c603d0be7c782bf60200000000ffffffffab8bbe2b74217af092d0088612718904321128cb9eaf396438067d83471b0e0f010000000001000000206e60f45a95746bc8c6fe2694148f105128064008c219ac10f08ad1d0ccf31301000000000000010001d3dd000000000000015102473045022100f0359c5f6dfb46651a311dbfe8d9e39f58cefbcea05ce1027c13bdc78da02fbe022069d7822d166d12d5d77b6821389cb783f949525adb70486f0f7e441380d4fb01232103db156837fe76dab8887ae80dd170c2da77ad301079939d343f1665bb35c0af6dac000000000000",
			"00200c23750d2119935019c5698c0c8cb6fc1f6b9d84457f2bf0dd12a2832f0ae0ed", 211560, ScriptVerify.P2SH | ScriptVerify.Witness, false)]
		// The same signature under CHECKSIG NOT: it must fail, so the spend is valid.
		[InlineData("02000000000102d3ed816e6a1a8faa1ca4180ee36131f5ab402e4d3a3e28ca823060eb174a151601000000232200209b4098a3d9613af787834a7aa08de5995fea937bdc6d86e0ed5e40d7beb5fe9700004000742e901fa084810519eb691fcd854d67658488f98a4902ea4b47c541cbb2de500100000000ffffffff020ff500000000000000f27d0100000000001976a914d06e8e059546b6f812ef9fd064fe15bb666e964a88ac024730450220374bb943ab19a246befd96722e6f369dbd20fc006c12d616e785a62d591094e2022100b38d741a350a391b0409fc11b611d4b1bf00c39ddcd15522b5deac0188e11001242103db156837fe76dab8887ae80dd170c2da77ad301079939d343f1665bb35c0af6dac910000000000",
			"a9143e869f919bffa678982e184b4a805afe3656673287", 781176, ScriptVerify.P2SH | ScriptVerify.Witness, true)]
		public void ScriptVerificationMatchesBitcoinCore(string txHex, string spentScriptPubKey, long spentAmount, ScriptVerify flags, bool expected)
		{
			var tx = Transaction.Parse(txHex, Network.Main);
			var spentOutput = new TxOut(Money.Satoshis(spentAmount), Script.FromHex(spentScriptPubKey));
			Assert.Equal(expected, tx.Inputs.FindIndexedInput(0).VerifyScript(spentOutput, flags, out var error));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void BIP65_tests()
		{
			BIP65_testsCore(
				Utils.UnixTimeToDateTime(510000000),
				Utils.UnixTimeToDateTime(509999999),
				false);
			BIP65_testsCore(
				Utils.UnixTimeToDateTime(510000000),
				Utils.UnixTimeToDateTime(510000000),
				true);
			BIP65_testsCore(
				Utils.UnixTimeToDateTime(510000000),
				Utils.UnixTimeToDateTime(510000001),
				true);

			BIP65_testsCore(
				1000,
				999,
				false);
			BIP65_testsCore(
				1000,
				1000,
				true);
			BIP65_testsCore(
				1000,
				1001,
				true);

			//Bad comparison
			BIP65_testsCore(
				1000,
				Utils.UnixTimeToDateTime(510000001),
				false);
			BIP65_testsCore(
				Utils.UnixTimeToDateTime(510000001),
				1000,
				false);

			Script s = new Script(OpcodeType.OP_CHECKLOCKTIMEVERIFY);
			Assert.Equal("OP_CLTV", s.ToString());
			s = new Script("OP_CHECKLOCKTIMEVERIFY");
			Assert.Equal("OP_CLTV", s.ToString());

			s = new Script("OP_NOP2");
			Assert.Equal("OP_CLTV", s.ToString());

			s = new Script("OP_HODL");
			Assert.Equal("OP_CLTV", s.ToString());
		}

		private void BIP65_testsCore(LockTime target, LockTime now, bool expectedResult)
		{
			Transaction tx = Network.CreateTransaction();
			tx.Inputs.Add();
			tx.Outputs.Add(new TxOut()
			{
				ScriptPubKey = new Script(Op.GetPushOp(target.Value), OpcodeType.OP_CHECKLOCKTIMEVERIFY)
			});

			Transaction spending = Network.CreateTransaction();
			spending.LockTime = now;
			spending.Inputs.Add(new TxIn(tx.Outputs.AsCoins().First().Outpoint, new Script()));
			spending.Inputs[0].Sequence = 1;

			Assert.Equal(expectedResult, spending.Inputs.AsIndexedInputs().First().VerifyScript(tx.Outputs[0]));

			spending.Inputs[0].Sequence = uint.MaxValue;
			Assert.False(spending.Inputs.AsIndexedInputs().First().VerifyScript(tx.Outputs[0]));
		}



		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanUseCompactVarInt()
		{
			var tests = new[]{
				new object[]{0UL, new byte[]{0}},
				new object[]{1UL, new byte[]{1}},
				new object[]{127UL, new byte[]{0x7F}},
				new object[]{128UL, new byte[]{0x80, 0x00}},
				new object[]{255UL, new byte[]{0x80, 0x7F}},
				new object[]{256UL, new byte[]{0x81, 0x00}},
				new object[]{16383UL, new byte[]{0xFE, 0x7F}},
				//new object[]{16384UL, new byte[]{0xFF, 0x00}},
				//new object[]{16511UL, new byte[]{0x80, 0xFF, 0x7F}},
				//new object[]{65535UL, new byte[]{0x82, 0xFD, 0x7F}},
				new object[]{(ulong)1 << 32, new byte[]{0x8E, 0xFE, 0xFE, 0xFF, 0x00}},
			};
			foreach (var test in tests)
			{
				ulong val = (ulong)test[0];
				byte[] expectedBytes = (byte[])test[1];

				AssertEx.CollectionEquals(new CompactVarInt(val, sizeof(ulong)).ToBytes(), expectedBytes);
				AssertEx.CollectionEquals(new CompactVarInt(val, sizeof(uint)).ToBytes(), expectedBytes);

				var compact = new CompactVarInt(sizeof(ulong));
				compact.ReadWrite(expectedBytes, Network.Main);
				Assert.Equal(val, compact.ToLong());

				compact = new CompactVarInt(sizeof(uint));
				compact.ReadWrite(expectedBytes, Network.Main);
				Assert.Equal(val, compact.ToLong());
			}

			foreach (var i in Enumerable.Range(0, 65535 * 4))
			{
				var compact = new CompactVarInt((ulong)i, sizeof(ulong));
				var bytes = compact.ToBytes();
				compact = new CompactVarInt(sizeof(ulong));
				compact.ReadWrite(bytes, Network.Main);
				Assert.Equal((ulong)i, compact.ToLong());
			}
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanExtractScriptCode()
		{
			var script = new Script("022b1300040df7414c0251433b7a2516e81689b02e33299c87ae870b5c9407b761 OP_DEPTH 3 OP_EQUAL OP_IF OP_SWAP 020524b8de0a1b57478f2d0e07aa9ea375b736f072281b3749fea044392bccfc52 OP_CHECKSIGVERIFY OP_CODESEPARATOR OP_CHECKSIG OP_ELSE 0 OP_CLTV OP_DROP OP_CHECKSIG OP_ENDIF");

			Assert.Throws<ArgumentOutOfRangeException>(() => script.ExtractScriptCode(-2));
			Assert.Throws<ArgumentOutOfRangeException>(() => script.ExtractScriptCode(1));

			Assert.Equal("OP_CHECKSIG OP_ELSE 0 OP_CLTV OP_DROP OP_CHECKSIG OP_ENDIF", script.ExtractScriptCode(0).ToString());

			Assert.Equal(script, script.ExtractScriptCode(-1));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanParseAndGeneratePayToTaprootScripts()
		{
			var pubkey = new TaprootPubKey(Encoders.Hex.DecodeData("53a1f6e454df1aa2776a2814a721372d6258050de330b3c6d10ee8f4e0dda343"));
			var scriptPubKey = new Script("1 53a1f6e454df1aa2776a2814a721372d6258050de330b3c6d10ee8f4e0dda343");
#pragma warning disable CS0618 // Type or member is obsolete
			Assert.Equal(scriptPubKey, PayToTaprootTemplate.Instance.GenerateScriptPubKey(pubkey));
#pragma warning restore CS0618 // Type or member is obsolete
			Assert.Equal(pubkey, PayToTaprootTemplate.Instance.ExtractScriptPubKeyParameters(scriptPubKey));
			Assert.True(PayToTaprootTemplate.Instance.CheckScriptSig(Script.Empty, scriptPubKey));
			Assert.False(PayToTaprootTemplate.Instance.CheckScriptSig(new Script("0"), scriptPubKey));

			// signature has wrong length
			scriptPubKey = new Script("1 53a1f6e454df1aa2776a2814a721372d6258050de330b3c6d10ee8f4e0dda34300");
			Assert.Null(PayToTaprootTemplate.Instance.ExtractScriptPubKeyParameters(scriptPubKey));

			// segwit version is missing
			scriptPubKey = new Script("53a1f6e454df1aa2776a2814a721372d6258050de330b3c6d10ee8f4e0dda343");
			Assert.Null(PayToTaprootTemplate.Instance.ExtractScriptPubKeyParameters(scriptPubKey));

			// too many witnesses
			scriptPubKey = new Script("1 53a1f6e454df1aa2776a2814a721372d6258050de330b3c6d10ee8f4e0dda343 00");
			Assert.Null(PayToTaprootTemplate.Instance.ExtractScriptPubKeyParameters(scriptPubKey));

			var sig = TaprootSignature.Parse(Encoders.Hex.DecodeData("e907831f80848d1069a5371b402410364bdf1c5f8307b0084c55f1ce2dca821525f66a4a85ea8b71e482a74f382d2ce5ebeee8fdb2172f477df4900d310536c0"));
			var witScript = new WitScript("e907831f80848d1069a5371b402410364bdf1c5f8307b0084c55f1ce2dca821525f66a4a85ea8b71e482a74f382d2ce5ebeee8fdb2172f477df4900d310536c0");
			Assert.Equal(witScript, PayToTaprootTemplate.Instance.GenerateWitScript(sig));

			var annex = new byte[] { 0x50 };
			witScript = new WitScript("e907831f80848d1069a5371b402410364bdf1c5f8307b0084c55f1ce2dca821525f66a4a85ea8b71e482a74f382d2ce5ebeee8fdb2172f477df4900d310536c0 50");
			Assert.Equal(witScript, PayToTaprootTemplate.Instance.GenerateWitScript(sig, annex));

			// first byte of annex is not 0x50
			annex = new byte[] { 0x00 };
			Assert.Throws<ArgumentException>(() => PayToTaprootTemplate.Instance.GenerateWitScript(sig, annex));

			// annex is empty
			annex = new byte[] { };
			Assert.Throws<ArgumentException>(() => PayToTaprootTemplate.Instance.GenerateWitScript(sig, annex));

			witScript = new WitScript("e907831f80848d1069a5371b402410364bdf1c5f8307b0084c55f1ce2dca821525f66a4a85ea8b71e482a74f382d2ce5ebeee8fdb2172f477df4900d310536c0");
			Assert.Equal(sig.ToBytes(), PayToTaprootTemplate.Instance.ExtractWitScriptParameters(witScript).TransactionSignature.ToBytes());
			Assert.Null(PayToTaprootTemplate.Instance.ExtractWitScriptParameters(witScript).Annex);

			witScript = new WitScript("e907831f80848d1069a5371b402410364bdf1c5f8307b0084c55f1ce2dca821525f66a4a85ea8b71e482a74f382d2ce5ebeee8fdb2172f477df4900d310536c0 50");
			annex = new byte[] { 0x50 };
			Assert.Equal(sig.ToBytes(), PayToTaprootTemplate.Instance.ExtractWitScriptParameters(witScript).TransactionSignature.ToBytes());
			Assert.Equal(annex, PayToTaprootTemplate.Instance.ExtractWitScriptParameters(witScript).Annex);

			// first byte of annex is not 0x50
			witScript = new WitScript("e907831f80848d1069a5371b402410364bdf1c5f8307b0084c55f1ce2dca821525f66a4a85ea8b71e482a74f382d2ce5ebeee8fdb2172f477df4900d310536c0 10");
			Assert.Null(PayToTaprootTemplate.Instance.ExtractWitScriptParameters(witScript));

			// annex is empty
			witScript = new WitScript("e907831f80848d1069a5371b402410364bdf1c5f8307b0084c55f1ce2dca821525f66a4a85ea8b71e482a74f382d2ce5ebeee8fdb2172f477df4900d310536c0");
			Assert.Null(PayToTaprootTemplate.Instance.ExtractWitScriptParameters(witScript).Annex);
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void PayToMultiSigTemplateShouldAcceptNonKeyParameters()
		{
			var tx = Transaction.Parse("0100000002f9cbafc519425637ba4227f8d0a0b7160b4e65168193d5af39747891de98b5b5000000006b4830450221008dd619c563e527c47d9bd53534a770b102e40faa87f61433580e04e271ef2f960220029886434e18122b53d5decd25f1f4acb2480659fea20aabd856987ba3c3907e0121022b78b756e2258af13779c1a1f37ea6800259716ca4b7f0b87610e0bf3ab52a01ffffffff42e7988254800876b69f24676b3e0205b77be476512ca4d970707dd5c60598ab00000000fd260100483045022015bd0139bcccf990a6af6ec5c1c52ed8222e03a0d51c334df139968525d2fcd20221009f9efe325476eb64c3958e4713e9eefe49bf1d820ed58d2112721b134e2a1a53034930460221008431bdfa72bc67f9d41fe72e94c88fb8f359ffa30b33c72c121c5a877d922e1002210089ef5fc22dd8bfc6bf9ffdb01a9862d27687d424d1fefbab9e9c7176844a187a014c9052483045022015bd0139bcccf990a6af6ec5c1c52ed8222e03a0d51c334df139968525d2fcd20221009f9efe325476eb64c3958e4713e9eefe49bf1d820ed58d2112721b134e2a1a5303210378d430274f8c5ec1321338151e9f27f4c676a008bdf8638d07c0b6be9ab35c71210378d430274f8c5ec1321338151e9f27f4c676a008bdf8638d07c0b6be9ab35c7153aeffffffff01a08601000000000017a914d8dacdadb7462ae15cd906f1878706d0da8660e68700000000", Network.Main);
			var redeemScript = PayToScriptHashTemplate.Instance.ExtractScriptSigParameters(tx.Inputs[1].ScriptSig).RedeemScript;
			var result = PayToMultiSigTemplate.Instance.ExtractScriptPubKeyParameters(redeemScript);
			Assert.Equal(2, result.PubKeys.Length);
			Assert.Equal(2, result.SignatureCount);
			Assert.Single(result.InvalidPubKeys);
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void PayToPubkeyHashTemplateDoNotCrashOnInvalidSig()
		{
			var data = Encoders.Hex.DecodeData("035c030441ef8fa580553f149a5422ba4b0038d160b07a28e6fe2e1041b940fe95b1553c040000000000000050db680300000000000002b0466f722050696572636520616e64205061756c");

			PayToPubkeyHashTemplate.Instance.ExtractScriptSigParameters(new Script(data));
		}

		[Fact]
		[Trait("Core", "Core")]
		public void sig_validinvalid()
		{
			Assert.False(TransactionSignature.IsValid(new byte[0]));
			var sigs = JArray.Parse(File.ReadAllText("data/sig_canonical.json"));
			foreach (var sig in sigs)
			{
				Assert.True(TransactionSignature.IsValid(Encoders.Hex.DecodeData(sig.ToString())));
			}

			sigs = JArray.Parse(File.ReadAllText("data/sig_noncanonical.json"));
			foreach (var sig in sigs)
			{
				if (((HexEncoder)Encoders.Hex).IsValid(sig.ToString()))
				{
					Assert.False(TransactionSignature.IsValid(Encoders.Hex.DecodeData(sig.ToString())));
				}
			}
		}

		[Fact]
		[Trait("Core", "Core")]
		public void script_json_tests()
		{
			var tests = TestCase.read_json("data/script_tests.json");
			foreach (var test in tests)
			{
				if (test.Count == 1)
					continue;
				int i = 0;

				Script wit = null;
				Money amount = Money.Zero;
				if (test[i] is JArray)
				{
					var array = (JArray)test[i];
					for (int ii = 0; ii < array.Count - 1; ii++)
					{
						wit += Encoders.Hex.DecodeData(array[ii].ToString());
					}
					amount = Money.Coins(((JValue)(array[array.Count - 1])).Value<decimal>());
					i++;
				}
				var scriptSig = ParseScript((string)test[i++]);
				var scriptPubKey = ParseScript((string)test[i++]);
				var flag = ParseFlag((string)test[i++]);
				var expectedError = ParseScriptError((string)test[i++]);
				var comment = i < test.Count ? (string)test[i++] : "no comment";

				Assert.Equal(scriptSig.ToString(), new Script(scriptSig.ToString()).ToString());
				Assert.Equal(scriptPubKey.ToString(), new Script(scriptPubKey.ToString()).ToString());

				AssertVerifyScript(wit, amount, scriptSig, scriptPubKey, flag, test.Index, comment, expectedError);
			}
		}

		private void AssertVerifyScript(WitScript wit, Money amount, Script scriptSig, Script scriptPubKey, ScriptVerify flags, int testIndex, string comment, ScriptError expectedError)
		{
			if (flags.HasFlag(ScriptVerify.CleanStack))
			{
				flags |= ScriptVerify.Witness;
				flags |= ScriptVerify.P2SH;
			}

			var creditingTransaction = CreateCreditingTransaction(scriptPubKey, amount);
			var spendingTransaction = CreateSpendingTransaction(wit, scriptSig, creditingTransaction);

			spendingTransaction.Inputs.FindIndexedInput(0).VerifyScript(new TxOut(amount, scriptPubKey), flags, out var actual);
			Assert.True(expectedError == actual, "Test : " + testIndex + " " + comment);
		}

		private static Transaction CreateSpendingTransaction(WitScript wit, Script scriptSig, Transaction creditingTransaction)
		{
			var spendingTransaction = Network.CreateTransaction();
			spendingTransaction.Inputs.Add(new OutPoint(creditingTransaction, 0), scriptSig, wit ?? WitScript.Empty);
			spendingTransaction.Outputs.Add(creditingTransaction.Outputs[0].Value, new Script());
			return spendingTransaction;
		}

		private static Transaction CreateCreditingTransaction(Script scriptPubKey, Money amount = null)
		{
			amount = amount ?? Money.Zero;
			var creditingTransaction = Network.CreateTransaction();
			creditingTransaction.Version = 1;
			creditingTransaction.LockTime = LockTime.Zero;
			creditingTransaction.Inputs.Add(scriptSig: new Script(OpcodeType.OP_0, OpcodeType.OP_0), sequence: Sequence.Final);
			creditingTransaction.Outputs.Add(amount, scriptPubKey);
			return creditingTransaction;
		}

		private ScriptError ParseScriptError(string str)
		{
			if (str == "OK")
				return ScriptError.OK;
			if (str == "EVAL_FALSE")
				return ScriptError.EvalFalse;
			if (str == "BAD_OPCODE")
				return ScriptError.BadOpCode;
			if (str == "UNBALANCED_CONDITIONAL")
				return ScriptError.UnbalancedConditional;
			if (str == "OP_RETURN")
				return ScriptError.OpReturn;
			if (str == "VERIFY")
				return ScriptError.Verify;
			if (str == "INVALID_ALTSTACK_OPERATION")
				return ScriptError.InvalidAltStackOperation;
			if (str == "INVALID_STACK_OPERATION")
				return ScriptError.InvalidStackOperation;
			if (str == "EQUALVERIFY")
				return ScriptError.EqualVerify;
			if (str == "DISABLED_OPCODE")
				return ScriptError.DisabledOpCode;
			if (str == "UNKNOWN_ERROR")
				return ScriptError.UnknownError;
			if (str == "DISCOURAGE_UPGRADABLE_NOPS")
				return ScriptError.DiscourageUpgradableNops;
			if (str == "PUSH_SIZE")
				return ScriptError.PushSize;
			if (str == "OP_COUNT")
				return ScriptError.OpCount;
			if (str == "STACK_SIZE")
				return ScriptError.StackSize;
			if (str == "SCRIPT_SIZE")
				return ScriptError.ScriptSize;
			if (str == "PUBKEY_COUNT")
				return ScriptError.PubkeyCount;
			if (str == "SIG_COUNT")
				return ScriptError.SigCount;
			if (str == "SIG_PUSHONLY")
				return ScriptError.SigPushOnly;
			if (str == "MINIMALDATA")
				return ScriptError.MinimalData;
			if (str == "PUBKEYTYPE")
				return ScriptError.PubKeyType;
			if (str == "SIG_DER")
				return ScriptError.SigDer;
			if (str == "WITNESS_MALLEATED")
				return ScriptError.WitnessMalleated;
			if (str == "WITNESS_MALLEATED_P2SH")
				return ScriptError.WitnessMalleatedP2SH;
			if (str == "WITNESS_PROGRAM_WITNESS_EMPTY")
				return ScriptError.WitnessProgramEmpty;
			if (str == "WITNESS_PROGRAM_MISMATCH")
				return ScriptError.WitnessProgramMissmatch;
			if (str == "WITNESS_PROGRAM_WRONG_LENGTH")
				return ScriptError.WitnessProgramWrongLength;
			if (str == "WITNESS_UNEXPECTED")
				return ScriptError.WitnessUnexpected;
			if (str == "SIG_HIGH_S")
				return ScriptError.SigHighS;
			if (str == "SIG_HASHTYPE")
				return ScriptError.SigHashType;
			if (str == "SIG_NULLDUMMY")
				return ScriptError.SigNullDummy;
			if (str == "CLEANSTACK")
				return ScriptError.CleanStack;
			if (str == "DISCOURAGE_UPGRADABLE_WITNESS_PROGRAM")
				return ScriptError.DiscourageUpgradableWitnessProgram;
			if (str == "NULLFAIL")
				return ScriptError.NullFail;
			if (str == "NEGATIVE_LOCKTIME")
				return ScriptError.NegativeLockTime;
			if (str == "UNSATISFIED_LOCKTIME")
				return ScriptError.UnsatisfiedLockTime;
			if (str == "MINIMALIF")
				return ScriptError.MinimalIf;
			if (str == "WITNESS_PUBKEYTYPE")
				return ScriptError.WitnessPubkeyType;
			throw new NotSupportedException(str);
		}

		private ScriptVerify ParseFlag(string flag)
		{
			ScriptVerify result = ScriptVerify.None;
			foreach (var p in flag.Split(',', '|').Select(p => p.Trim().ToUpperInvariant()))
			{
				if (p == "P2SH")
					result |= ScriptVerify.P2SH;
				else if (p == "STRICTENC")
					result |= ScriptVerify.StrictEnc;
				else if (p == "MINIMALDATA")
				{
					result |= ScriptVerify.MinimalData;
				}
				else if (p == "DERSIG")
				{
					result |= ScriptVerify.DerSig;
				}
				else if (p == "SIGPUSHONLY")
				{
					result |= ScriptVerify.SigPushOnly;
				}
				else if (p == "NULLDUMMY")
				{
					result |= ScriptVerify.NullDummy;
				}
				else if (p == "LOW_S")
				{
					result |= ScriptVerify.LowS;
				}
				else if (p == "")
				{
				}
				else if (p == "DISCOURAGE_UPGRADABLE_NOPS")
				{
					result |= ScriptVerify.DiscourageUpgradableNops;
				}
				else if (p == "CLEANSTACK")
				{
					result |= ScriptVerify.CleanStack;
				}
				else if (p == "WITNESS")
				{
					result |= ScriptVerify.Witness;
				}
				else if (p == "DISCOURAGE_UPGRADABLE_WITNESS_PROGRAM")
				{
					result |= ScriptVerify.DiscourageUpgradableWitnessProgram;
				}
				else if (p == "CHECKSEQUENCEVERIFY")
				{
					result |= ScriptVerify.CheckSequenceVerify;
				}
				else if (p == "NULLFAIL")
				{
					result |= ScriptVerify.NullFail;
				}
				else if (p == "MINIMALIF")
				{
					result |= ScriptVerify.MinimalIf;
				}
				else if (p == "WITNESS_PUBKEYTYPE")
				{
					result |= ScriptVerify.WitnessPubkeyType;
				}
				else if (p == "TAPROOT")
				{
					result |= ScriptVerify.Taproot;
				}
				else if (p == "CHECKLOCKTIMEVERIFY")
				{
					result |= ScriptVerify.CheckLockTimeVerify;
				}
				else
					throw new NotSupportedException(p);
			}
			return result;
		}

		[Fact]
		[Trait("Core", "Core")]
		public void script_standard_push()
		{
			for (int i = -1; i < 1000; i++)
			{
				Script script = new Script(Op.GetPushOp(i).ToBytes());
				Assert.True(script.IsPushOnly, "Number " + i + " is not pure push.");
				Assert.True(script.HasCanonicalPushes, "Number " + i + " push is not canonical.");
			}

			for (int i = 0; i < 1000; i++)
			{
				var data = Enumerable.Range(0, i).Select(_ => (byte)0x49).ToArray();
				Script script = new Script(Op.GetPushOp(data).ToBytes());
				Assert.True(script.IsPushOnly, "Length " + i + " is not pure push.");
				Assert.True(script.HasCanonicalPushes, "Length " + i + " push is not canonical.");
			}
		}


		Script sign_multisig(Script scriptPubKey, Key[] keys, Transaction transaction)
		{
			uint256 hash = transaction.GetSignatureHash(scriptPubKey, 0, SigHash.All);

			List<Op> ops = new List<Op>();
			//CScript result;
			//
			// NOTE: CHECKMULTISIG has an unfortunate bug; it requires
			// one extra item on the stack, before the signatures.
			// Putting OP_0 on the stack is the workaround;
			// fixing the bug would mean splitting the block chain (old
			// clients would not accept new CHECKMULTISIG transactions,
			// and vice-versa)
			//
			ops.Add(OpcodeType.OP_0);
			foreach (Key key in keys)
			{
				var vchSig = key.Sign(hash).ToDER().ToList();
				vchSig.Add((byte)SigHash.All);
				ops.Add(Op.GetPushOp(vchSig.ToArray()));
			}
			return new Script(ops.ToArray());
		}

		Script sign_multisig(Script scriptPubKey, Key key, Transaction transaction)
		{
			return sign_multisig(scriptPubKey, new Key[] { key }, transaction);
		}
		ScriptVerify flags = ScriptVerify.P2SH | ScriptVerify.StrictEnc;
		[Fact]
		[Trait("Core", "Core")]
		public void script_CHECKMULTISIG12()
		{
			Key key1 = new Key(true);
			Key key2 = new Key(false);
			Key key3 = new Key(true);

			Script scriptPubKey12 = new Script(
					OpcodeType.OP_1,
					Op.GetPushOp(key1.PubKey.ToBytes()),
					Op.GetPushOp(key2.PubKey.ToBytes()),
					OpcodeType.OP_2,
					OpcodeType.OP_CHECKMULTISIG
				);

			Transaction txFrom12 = Network.CreateTransaction();
			txFrom12.Inputs.Add();
			txFrom12.Outputs.Add(new TxOut());
			txFrom12.Outputs[0].ScriptPubKey = scriptPubKey12;


			Transaction txTo12 = Network.CreateTransaction();
			txTo12.Inputs.Add(new TxIn());
			txTo12.Outputs.Add(new TxOut());
			txTo12.Inputs[0].PrevOut.N = 0;
			txTo12.Inputs[0].PrevOut.Hash = txFrom12.GetHash();
			txTo12.Outputs[0].Value = 1UL;
			txTo12.Inputs[0].ScriptSig = sign_multisig(scriptPubKey12, key1, txTo12);

			AssertValidScript(txFrom12.Outputs[0], txTo12, 0, flags);
			txTo12.Outputs[0].Value = 2UL;
			AssertInvalidScript(txFrom12.Outputs[0], txTo12, 0, flags);

			txTo12.Inputs[0].ScriptSig = sign_multisig(scriptPubKey12, key2, txTo12);
			AssertValidScript(txFrom12.Outputs[0], txTo12, 0, flags);

			txTo12.Inputs[0].ScriptSig = sign_multisig(scriptPubKey12, key3, txTo12);
			AssertInvalidScript(txFrom12.Outputs[0], txTo12, 0, flags);
		}

		[Fact]
		[Trait("Core", "Core")]
		public void script_CHECKMULTISIG23()
		{
			Key key1 = new Key(true);
			Key key2 = new Key(false);
			Key key3 = new Key(true);
			Key key4 = new Key(false);

			Script scriptPubKey23 = new Script(
					OpcodeType.OP_2,
					Op.GetPushOp(key1.PubKey.ToBytes()),
					Op.GetPushOp(key2.PubKey.ToBytes()),
					Op.GetPushOp(key3.PubKey.ToBytes()),
					OpcodeType.OP_3,
					OpcodeType.OP_CHECKMULTISIG
				);


			var txFrom23 = Network.CreateTransaction();
			txFrom23.Inputs.Add();
			txFrom23.Outputs.Add(new TxOut());
			txFrom23.Outputs[0].ScriptPubKey = scriptPubKey23;

			var txTo23 = Network.CreateTransaction();
			txTo23.Inputs.Add(new TxIn());
			txTo23.Outputs.Add(new TxOut());
			txTo23.Inputs[0].PrevOut.N = 0;
			txTo23.Inputs[0].PrevOut.Hash = txFrom23.GetHash();
			txTo23.Outputs[0].Value = 1UL;

			var keys = new Key[] { key1, key2 };
			txTo23.Inputs[0].ScriptSig = sign_multisig(scriptPubKey23, keys, txTo23);
			AssertValidScript(txFrom23.Outputs[0], txTo23, 0, flags);

			keys = new Key[] { key1, key3 };
			txTo23.Inputs[0].ScriptSig = sign_multisig(scriptPubKey23, keys, txTo23);
			AssertValidScript(txFrom23.Outputs[0], txTo23, 0, flags);

			keys = new Key[] { key2, key3 };
			txTo23.Inputs[0].ScriptSig = sign_multisig(scriptPubKey23, keys, txTo23);
			AssertValidScript(txFrom23.Outputs[0], txTo23, 0, flags);

			keys = new Key[] { key2, key2 }; // Can't re-use sig
			txTo23.Inputs[0].ScriptSig = sign_multisig(scriptPubKey23, keys, txTo23);
			AssertInvalidScript(txFrom23.Outputs[0], txTo23, 0, flags);

			keys = new Key[] { key2, key1 }; // sigs must be in correct order
			txTo23.Inputs[0].ScriptSig = sign_multisig(scriptPubKey23, keys, txTo23);
			AssertInvalidScript(txFrom23.Outputs[0], txTo23, 0, flags);

			keys = new Key[] { key3, key2 }; // sigs must be in correct order
			txTo23.Inputs[0].ScriptSig = sign_multisig(scriptPubKey23, keys, txTo23);
			AssertInvalidScript(txFrom23.Outputs[0], txTo23, 0, flags);

			keys = new Key[] { key4, key2 };// sigs must match pubkeys
			txTo23.Inputs[0].ScriptSig = sign_multisig(scriptPubKey23, keys, txTo23);
			AssertInvalidScript(txFrom23.Outputs[0], txTo23, 0, flags);

			keys = new Key[] { key1, key4 };// sigs must match pubkeys
			txTo23.Inputs[0].ScriptSig = sign_multisig(scriptPubKey23, keys, txTo23);
			AssertInvalidScript(txFrom23.Outputs[0], txTo23, 0, flags);

			keys = new Key[0]; // Must have signatures
			txTo23.Inputs[0].ScriptSig = sign_multisig(scriptPubKey23, keys, txTo23);
			AssertInvalidScript(txFrom23.Outputs[0], txTo23, 0, flags);
		}

		private void AssertInvalidScript(TxOut txOut, Transaction tx, int n, ScriptVerify verify)
		{
			Assert.False(tx.Inputs.FindIndexedInput(n).VerifyScript(txOut, verify, out _));
		}

		private void AssertValidScript(TxOut txOut, Transaction tx, int n, ScriptVerify verify)
		{
			Assert.True(tx.Inputs.FindIndexedInput(n).VerifyScript(txOut, verify, out _));
		}

		[Fact]
		[Trait("Core", "Core")]
		public void script_single_hashtype()
		{
			var tx = Transaction.Parse("010000000390d31c6107013d754529d8818eff285fe40a3e7635f6930fec5d12eb02107a43010000006b483045022100f40815ae3c81a0dd851cc8d376d6fd226c88416671346a9033468cca2cdcc6c202204f764623903e6c4bed1b734b75d82c40f1725e4471a55ad4f51218f86130ac038321033d710ab45bb54ac99618ad23b3c1da661631aa25f23bfe9d22b41876f1d46e4effffffff3ff04a68e22bdd52e7c8cb848156d2d158bd5515b3c50adabc87d0ca2cd3482d010000006a4730440220598d263c107004008e9e26baa1e770be30fd31ee55ded1898f7c00da05a75977022045536bead322ca246779698b9c3df3003377090f41afeca7fb2ce9e328ec4af2832102b738b531def73020bd637f32935924cc88549c8206976226d968edd3a42fc2d7ffffffff46a8dc8970eb96622f27a516adcf40e0fcec5731e7556e174f2a271aef6861c7010000006b483045022100c5b90a777a9fdc90c208dbef7290d1fc1be651f47151ee4ccff646872a454cf90220640cfbc4550446968fbbe9d12528f3adf7d87b31541569c59e790db8a220482583210391332546e22bbe8fe3af54addfad6f8b83d05fa4f5e047593d4c07ae938795beffffffff028036be26000000001976a914ddfb29efad43a667465ac59ff14dc6442a1adfca88ac3d5cba01000000001976a914b64dde7a505a13ca986c40e86e984a8dc81368b688ac00000000", Network.Main);
			var scriptPubKey = new Script("OP_DUP OP_HASH160 34fea2c5a75414fd945273ae2d029ce1f28dafcf OP_EQUALVERIFY OP_CHECKSIG");
			var txout = tx.Outputs.CreateNewTxOut(Money.Zero, scriptPubKey);
			Assert.True(tx.Inputs.AsIndexedInputs().ToArray()[2].VerifyScript(txout, out ScriptError error));
		}

		[Fact]
		[Trait("Core", "Core")]
		public void script_combineSigs()
		{
			Key[] keys = new[] { new Key(), new Key(), new Key() };
			var txFrom = CreateCreditingTransaction(keys[0].PubKey.Hash.ScriptPubKey);
			var txTo = CreateSpendingTransaction(null, new Script(), txFrom);

			Script scriptPubKey = txFrom.Outputs[0].ScriptPubKey;
			Script scriptSig = txTo.Inputs[0].ScriptSig;

			Script empty = new Script();
			Script combined = Script.CombineSignatures(scriptPubKey, txTo, 0, empty, empty);
			Assert.True(combined.ToBytes().Length == 0);

			// Single signature case:
			SignSignature(keys, txFrom, txTo, 0); // changes scriptSig
			scriptSig = txTo.Inputs[0].ScriptSig;
			combined = Script.CombineSignatures(scriptPubKey, txTo, 0, scriptSig, empty);
			Assert.True(combined == scriptSig);
			combined = Script.CombineSignatures(scriptPubKey, txTo, 0, empty, scriptSig);
			Assert.True(combined == scriptSig);
			Script scriptSigCopy = scriptSig.Clone();
			// Signing again will give a different, valid signature:
			SignSignature(keys, txFrom, txTo, 0);
			scriptSig = txTo.Inputs[0].ScriptSig;

			combined = Script.CombineSignatures(scriptPubKey, txTo, 0, scriptSigCopy, scriptSig);
			Assert.True(combined == scriptSigCopy || combined == scriptSig);


			// P2SH, single-signature case:
			Script pkSingle = PayToPubkeyTemplate.Instance.GenerateScriptPubKey(keys[0].PubKey);
			scriptPubKey = pkSingle.Hash.ScriptPubKey;
			txFrom.Outputs[0].ScriptPubKey = scriptPubKey;
			txTo.Inputs[0].PrevOut = new OutPoint(txFrom, 0);

			SignSignature(keys, txFrom, txTo, 0, pkSingle);
			scriptSig = txTo.Inputs[0].ScriptSig;

			combined = Script.CombineSignatures(scriptPubKey, txTo, 0, scriptSig, empty);
			Assert.True(combined == scriptSig);

			combined = Script.CombineSignatures(scriptPubKey, txTo, 0, empty, scriptSig);
			scriptSig = txTo.Inputs[0].ScriptSig;
			Assert.True(combined == scriptSig);
			scriptSigCopy = scriptSig.Clone();

			SignSignature(keys, txFrom, txTo, 0);
			scriptSig = txTo.Inputs[0].ScriptSig;

			combined = Script.CombineSignatures(scriptPubKey, txTo, 0, scriptSigCopy, scriptSig);
			Assert.True(combined == scriptSigCopy || combined == scriptSig);
			// dummy scriptSigCopy with placeholder, should always choose non-placeholder:
			scriptSigCopy = new Script(OpcodeType.OP_0, Op.GetPushOp(pkSingle.ToBytes()));
			combined = Script.CombineSignatures(scriptPubKey, txTo, 0, scriptSigCopy, scriptSig);
			Assert.True(combined == scriptSig);
			combined = Script.CombineSignatures(scriptPubKey, txTo, 0, scriptSig, scriptSigCopy);
			Assert.True(combined == scriptSig);

			// Hardest case:  Multisig 2-of-3
			scriptPubKey = PayToMultiSigTemplate.Instance.GenerateScriptPubKey(2, keys.Select(k => k.PubKey).ToArray());
			txFrom.Outputs[0].ScriptPubKey = scriptPubKey;
			txTo.Inputs[0].PrevOut = new OutPoint(txFrom, 0);

			SignSignature(keys, txFrom, txTo, 0);
			scriptSig = txTo.Inputs[0].ScriptSig;

			combined = Script.CombineSignatures(scriptPubKey, txTo, 0, scriptSig, empty);
			Assert.True(combined == scriptSig);
			combined = Script.CombineSignatures(scriptPubKey, txTo, 0, empty, scriptSig);
			Assert.True(combined == scriptSig);

			// A couple of partially-signed versions:
			uint256 hash1 = txTo.GetSignatureHash(scriptPubKey, 0, SigHash.All);
			var sig1 = new TransactionSignature(keys[0].Sign(hash1), SigHash.All);

			uint256 hash2 = txTo.GetSignatureHash(scriptPubKey, 0, SigHash.None);
			var sig2 = new TransactionSignature(keys[1].Sign(hash2), SigHash.None);


			uint256 hash3 = txTo.GetSignatureHash(scriptPubKey, 0, SigHash.Single);
			var sig3 = new TransactionSignature(keys[2].Sign(hash3), SigHash.Single);


			// Not fussy about order (or even existence) of placeholders or signatures:
			Script partial1a = new Script() + OpcodeType.OP_0 + Op.GetPushOp(sig1.ToBytes()) + OpcodeType.OP_0;
			Script partial1b = new Script() + OpcodeType.OP_0 + OpcodeType.OP_0 + Op.GetPushOp(sig1.ToBytes());
			Script partial2a = new Script() + OpcodeType.OP_0 + Op.GetPushOp(sig2.ToBytes());
			Script partial2b = new Script() + Op.GetPushOp(sig2.ToBytes()) + OpcodeType.OP_0;
			Script partial3a = new Script() + Op.GetPushOp(sig3.ToBytes());
			Script partial3b = new Script() + OpcodeType.OP_0 + OpcodeType.OP_0 + Op.GetPushOp(sig3.ToBytes());
			Script partial3c = new Script() + OpcodeType.OP_0 + Op.GetPushOp(sig3.ToBytes()) + OpcodeType.OP_0;
			Script complete12 = new Script() + OpcodeType.OP_0 + Op.GetPushOp(sig1.ToBytes()) + Op.GetPushOp(sig2.ToBytes());
			Script complete13 = new Script() + OpcodeType.OP_0 + Op.GetPushOp(sig1.ToBytes()) + Op.GetPushOp(sig3.ToBytes());
			Script complete23 = new Script() + OpcodeType.OP_0 + Op.GetPushOp(sig2.ToBytes()) + Op.GetPushOp(sig3.ToBytes());

			combined = Script.CombineSignatures(scriptPubKey, txTo, 0, partial1a, partial1b);
			Assert.True(combined == partial1a);
			combined = Script.CombineSignatures(scriptPubKey, txTo, 0, partial1a, partial2a);
			Assert.True(combined == complete12);
			combined = Script.CombineSignatures(scriptPubKey, txTo, 0, partial2a, partial1a);
			Assert.True(combined == complete12);
			combined = Script.CombineSignatures(scriptPubKey, txTo, 0, partial1b, partial2b);
			Assert.True(combined == complete12);
			combined = Script.CombineSignatures(scriptPubKey, txTo, 0, partial3b, partial1b);
			Assert.True(combined == complete13);
			combined = Script.CombineSignatures(scriptPubKey, txTo, 0, partial2a, partial3a);
			Assert.True(combined == complete23);
			combined = Script.CombineSignatures(scriptPubKey, txTo, 0, partial3b, partial2b);
			Assert.True(combined == complete23);
			combined = Script.CombineSignatures(scriptPubKey, txTo, 0, partial3b, partial3a);
			Assert.True(combined == partial3c);
		}

		[Theory]
		[InlineData(3, true)]
		[InlineData(417, false)]
		[Trait("Core", "Core")]
		public void script_combineSigs_handles_nested_redeem_scripts(int nestingDepth, bool includeP2Wsh)
		{
			var nestedScript = new Script().Hash.ScriptPubKey;
			var nestedWitnessScript = new Script().WitHash.ScriptPubKey;
			var terminalScript = new Script(OpcodeType.OP_RETURN);

			Script CreateScriptSig(byte value)
			{
				var scriptSig = new Script(Op.GetPushOp(new[] { value }), Op.GetPushOp(terminalScript.ToBytes()));
				for (var i = 1; i < nestingDepth; i++)
					scriptSig += Op.GetPushOp((includeP2Wsh && i % 2 != 0 ? nestedWitnessScript : nestedScript).ToBytes());
				return scriptSig;
			}

			var transaction = Network.Main.CreateTransaction();
			transaction.Inputs.Add(new TxIn());
			var scriptSig1 = CreateScriptSig(1);
			var scriptSig2 = CreateScriptSig(2);

			// 417 is the deepest chain of 23-byte P2SH programs that fits in EvalScript's
			// 10,000-byte script limit. Combining it must not consume call-stack depth.
			Assert.True(scriptSig1.Length <= 10_000);
			Assert.Equal(scriptSig1, Script.CombineSignatures(nestedScript, transaction, 0, scriptSig1, scriptSig2));
		}

		private void SignSignature(Key[] keys, Transaction txFrom, Transaction txTo, int n, params Script[] knownRedeems)
		{
			Network.Main.CreateTransactionBuilder()
				.AddKeys(keys)
				.AddKnownRedeems(knownRedeems)
				.AddCoins(txFrom)
				.SignTransactionInPlace(txTo);
		}

		[Fact]
		[Trait("Core", "Core")]
		public void script_PushData()
		{
			// Check that PUSHDATA1, PUSHDATA2, and PUSHDATA4 create the same value on
			// the stack as the 1-75 opcodes do.
			var direct = new Script(new byte[] { 1, 0x5a });
			var pushdata1 = new Script(new byte[] { (byte)OpcodeType.OP_PUSHDATA1, 1, 0x5a });
			var pushdata2 = new Script(new byte[] { (byte)OpcodeType.OP_PUSHDATA2, 1, 0, 0x5a });
			var pushdata4 = new Script(new byte[] { (byte)OpcodeType.OP_PUSHDATA4, 1, 0, 0, 0, 0x5a });

			var context = new ScriptEvaluationContext()
			{
				ScriptVerify = ScriptVerify.P2SH
			};
			var directStack = context.Clone();
			Assert.True(directStack.EvalScript(direct, new TransactionChecker(Network.CreateTransaction(), 0), HashVersion.Original));

			var pushdata1Stack = context.Clone();
			Assert.True(pushdata1Stack.EvalScript(pushdata1, new TransactionChecker(Network.CreateTransaction(), 0), HashVersion.Original));
			AssertEx.StackEquals(pushdata1Stack.Stack, directStack.Stack);


			var pushdata2Stack = context.Clone();
			Assert.True(pushdata2Stack.EvalScript(pushdata2, new TransactionChecker(Network.CreateTransaction(), 0), HashVersion.Original));
			AssertEx.StackEquals(pushdata2Stack.Stack, directStack.Stack);

			var pushdata4Stack = context.Clone();
			Assert.True(pushdata4Stack.EvalScript(pushdata4, new TransactionChecker(Network.CreateTransaction(), 0), HashVersion.Original));
			AssertEx.StackEquals(pushdata4Stack.Stack, directStack.Stack);
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void VerifyScriptClearsStackButEvalScriptDoesNot()
		{
			var context = new ScriptEvaluationContext();
			var checker = new TransactionChecker(Network.CreateTransaction(), 0);

			Assert.True(context.EvalScript(new Script("1"), checker, HashVersion.Original));
			Assert.Single(context.Stack);
			Assert.True(context.VerifyScript(Script.Empty, WitScript.Empty, new Script("OP_DEPTH 0 OP_EQUAL"), checker));
			Assert.Single(context.Stack);

			Assert.True(context.EvalScript(new Script("1"), checker, HashVersion.Original));
			Assert.Equal(2, context.Stack.Count);
		}

		[Theory]
		[InlineData(OpcodeType.OP_CHECKMULTISIG)]
		[InlineData(OpcodeType.OP_CHECKMULTISIGVERIFY)]
		public void TapscriptRejectsCheckMultiSig(OpcodeType opcode)
		{
			var script = new Script(new byte[] { 0, 0, 0, (byte)opcode });
			var context = new ScriptEvaluationContext();

			Assert.False(context.EvalScript(script, new TransactionChecker(Network.CreateTransaction(), 0), HashVersion.Tapscript));
			Assert.Equal(ScriptError.TapscriptCheckMultiSig, context.Error);
		}

		[Fact]
		public void TapscriptHandlesDeepConditionals()
		{
			const int depth = 10_000;
			var bytes = new byte[depth * 3 + 1];
			var offset = 0;
			for (var i = 0; i < depth; i++)
			{
				bytes[offset++] = (byte)OpcodeType.OP_1;
				bytes[offset++] = (byte)OpcodeType.OP_IF;
			}
			for (var i = 0; i < depth; i++)
				bytes[offset++] = (byte)OpcodeType.OP_ENDIF;
			bytes[offset] = (byte)OpcodeType.OP_1;

			var context = new ScriptEvaluationContext();
			Assert.True(context.EvalScript(new Script(bytes), new TransactionChecker(Network.CreateTransaction(), 0), HashVersion.Tapscript));
			Assert.Equal(ScriptError.OK, context.Error);
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void script_OPNIP()
		{
			var context = new ScriptEvaluationContext()
			{
				ScriptVerify = ScriptVerify.P2SH
			};
			var directStack = context.Clone();
			var direct = new Script(Encoders.Hex.DecodeData("000360670000005b770100000000005b770100000000000008777760779f00000877776077"));
			var res = directStack.EvalScript(direct, new TransactionChecker(Network.CreateTransaction(), 0), HashVersion.Original);
			Assert.True(res);
		}

		static Network Network => Network.Main;

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanParseAndGeneratePayToPubKeyScript()
		{
			var scriptPubKey = new Script("OP_DUP OP_HASH160 b72a6481ec2c2e65aa6bd9b42e213dce16fc6217 OP_EQUALVERIFY OP_CHECKSIG");
			var pubKey = PayToPubkeyHashTemplate.Instance.ExtractScriptPubKeyParameters(scriptPubKey);
			Assert.Equal("b72a6481ec2c2e65aa6bd9b42e213dce16fc6217", pubKey.ToString());
			var scriptSig = new Script("3044022064f45a382a15d3eb5e7fe72076eec4ef0f56fde1adfd710866e729b9e5f3383d02202720a895914c69ab49359087364f06d337a2138305fbc19e20d18da78415ea9301 0364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27c");

			var sigResult = PayToPubkeyHashTemplate.Instance.ExtractScriptSigParameters(scriptSig);
			Assert.Equal("3044022064f45a382a15d3eb5e7fe72076eec4ef0f56fde1adfd710866e729b9e5f3383d02202720a895914c69ab49359087364f06d337a2138305fbc19e20d18da78415ea9301", Encoders.Hex.EncodeData(sigResult.TransactionSignature.ToBytes()));
			Assert.Equal("0364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27c", sigResult.PublicKey.ToString());

			Assert.Equal(PayToPubkeyHashTemplate.Instance.GenerateScriptSig(sigResult.TransactionSignature, sigResult.PublicKey).ToString(), scriptSig.ToString());
			Assert.Equal(PayToPubkeyHashTemplate.Instance.GenerateScriptPubKey(pubKey).ToString(), scriptPubKey.ToString());

			scriptSig = new Script("0 0364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27c");

			sigResult = PayToPubkeyHashTemplate.Instance.ExtractScriptSigParameters(scriptSig);
			Assert.Null(sigResult.TransactionSignature);

			var scriptSig2 = PayToPubkeyHashTemplate.Instance.GenerateScriptSig(sigResult);
			Assert.Equal(scriptSig.ToString(), scriptSig2.ToString());
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanParseAndGeneratePayToPubkey()
		{
			string scriptPubKey = "0364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27c OP_CHECKSIG";
			var pub = PayToPubkeyTemplate.Instance.ExtractScriptPubKeyParameters(new Script(scriptPubKey));
			Assert.Equal("0364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27c", pub.ToHex());

			scriptPubKey = "0464bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27cff45c67d5f7be479215e9a27cea37afe1a00fa968ae3cbad128c9cee403844b7 OP_CHECKSIG";
			pub = PayToPubkeyTemplate.Instance.ExtractScriptPubKeyParameters(new Script(scriptPubKey));
			Assert.Equal("0464bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27cff45c67d5f7be479215e9a27cea37afe1a00fa968ae3cbad128c9cee403844b7", pub.ToHex());

			scriptPubKey = "9964bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27c OP_CHECKSIG";
			pub = PayToPubkeyTemplate.Instance.ExtractScriptPubKeyParameters(new Script(scriptPubKey));
			Assert.Null(pub);

			var malformedBytes = PayToPubkeyTemplate.Instance.GenerateScriptPubKey(new Key().PubKey).ToBytes();
			malformedBytes[0] = (byte)OpcodeType.OP_NOP;
			var malformed = Script.FromBytesUnsafe(malformedBytes);
			Assert.False(PayToPubkeyTemplate.Instance.CheckScriptPubKey(malformed));
			Assert.Null(PayToPubkeyTemplate.Instance.ExtractScriptPubKeyParameters(malformed));

			string scriptSig = "3044022064f45a382a15d3eb5e7fe72076eec4ef0f56fde1adfd710866e729b9e5f3383d02202720a895914c69ab49359087364f06d337a2138305fbc19e20d18da78415ea9301";
			var sig = PayToPubkeyTemplate.Instance.ExtractScriptSigParameters(new Script(scriptSig));
			Assert.NotNull(sig);
			Assert.True(PayToPubkeyTemplate.Instance.CheckScriptSig(new Script(scriptSig), null));

			scriptSig = "0044022064f45a382a15d3eb5e7fe72076eec4ef0f56fde1adfd710866e729b9e5f3383d02202720a895914c69ab49359087364f06d337a2138305fbc19e20d18da78415ea9301";
			sig = PayToPubkeyTemplate.Instance.ExtractScriptSigParameters(new Script(scriptSig));
			Assert.Null(sig);
			Assert.False(PayToPubkeyTemplate.Instance.CheckScriptSig(new Script(scriptSig), null));

			scriptSig = Encoders.Hex.EncodeData(TransactionSignature.Empty.ToBytes());
			sig = PayToPubkeyTemplate.Instance.ExtractScriptSigParameters(new Script(scriptSig));
			Assert.NotNull(sig);
			Assert.True(PayToPubkeyTemplate.Instance.CheckScriptSig(new Script(scriptSig), null));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanSerializeDeserializeVarInt()
		{
			var testCases = new (byte[] Bytes, ulong Value)[]
			{
				(Bytes: new byte[] { 0 }, Value: 0),
				(Bytes: new byte[] { 1 }, Value: 1),
				(Bytes: new byte[] { 0xFD-1  }, Value: 0xFD-1),
				(Bytes: new byte[] { 0xFD, 0xFD, 0x00 }, Value: 0xFD),
				(Bytes: new byte[] { 0xFD, 0xFF, 0xFF }, Value: 0xFFFF),
				(Bytes: new byte[] { 0xFE, 0x00, 0x00, 0x01, 0x00 }, Value: 0x00010000),
				(Bytes: new byte[] { 0xFE, 0xFF, 0xFF, 0xFF, 0xFF }, Value: 0xFFFFFFFF),
				(Bytes: new byte[] { 0xFF, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00 }, Value: 0x0000000100000000),
				(Bytes: new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF }, Value: 0xFFFFFFFFFFFFFFFF)
			};
			foreach (var testCase in testCases)
			{
				var stream = new BitcoinStream(testCase.Bytes);
				Assert.Equal(testCase.Value, VarInt.StaticRead(stream));
				var ms = new MemoryStream();
				stream = new BitcoinStream(ms, true);
				VarInt.StaticWrite(stream, testCase.Value);
				var actualBytes = ms.ToArray();
				Assert.Equal(Encoders.Hex.EncodeData(testCase.Bytes), Encoders.Hex.EncodeData(actualBytes));
			}

			// Test on non canonic values
			var nonCanonicalTestCases = new byte[][]
			{
				new byte[] { 0xFD, 0x01, 0x00 },
				new byte[] { 0xFE, 0x01, 0x00, 0x00, 0x00 },
				new byte[] { 0xFF, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 },
			};
			Assert.All(nonCanonicalTestCases,
				testCase => Assert.Throws<InvalidDataException>(
					()=> VarInt.StaticRead(new BitcoinStream(testCase))));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanParseAndGenerateSegwitScripts()
		{
			var pubkey = new PubKey("03a65786c1a48d4167aca08cf6eb8eed081e13f45c02dc6000fd8f3bb16242579a");
			var scriptPubKey = new Script("0 05481b7f1d90c5a167a15b00e8af76eb6984ea59");
			Assert.Equal(scriptPubKey, PayToWitPubKeyHashTemplate.Instance.GenerateScriptPubKey(pubkey));
			Assert.Equal(scriptPubKey, PayToWitPubKeyHashTemplate.Instance.GenerateScriptPubKey(pubkey.WitHash));
			Assert.Equal(scriptPubKey, PayToWitPubKeyHashTemplate.Instance.GenerateScriptPubKey((BitcoinWitPubKeyAddress)pubkey.WitHash.GetAddress(Network.Main)));
			var expected = new WitScript("304402206104c335e4adbb920184957f9f710b09de17d015329fde6807b9d321fd2142db02200b24ad996b4aa4ff103000348b5ad690abfd9fddae546af9e568394ed4a8311301 03a65786c1a48d4167aca08cf6eb8eed081e13f45c02dc6000fd8f3bb16242579a");
			var actual = PayToWitPubKeyHashTemplate.Instance.GenerateWitScript(new PayToWitPubkeyHashScriptSigParameters(new TransactionSignature(Encoders.Hex.DecodeData("304402206104c335e4adbb920184957f9f710b09de17d015329fde6807b9d321fd2142db02200b24ad996b4aa4ff103000348b5ad690abfd9fddae546af9e568394ed4a8311301")), pubkey));
			Assert.Equal(expected, actual);

			// should be able to parse if signature is empty in p2wpkh.
			var witScriptWithoutSig = PayToWitPubKeyHashTemplate.Instance.GenerateWitScript(null, pubkey);
			var actualParam = PayToWitPubKeyHashTemplate.Instance.ExtractWitScriptParameters(witScriptWithoutSig);
			Assert.NotNull(actualParam);
			Assert.Equal(pubkey, actualParam.PublicKey);

			var script = new Script("0 03a65786c1a48d4167aca08cf6eb8eed081e13f45c02dc6000fd8f3bb16242579a").ToWitScript();
			var actualParam2 = PayToWitPubKeyHashTemplate.Instance.ExtractWitScriptParameters(script);
			Assert.NotNull(actualParam2);
			Assert.Equal(pubkey, actualParam2.PublicKey);
			var uncompressedPubKey = pubkey.Decompress();
			var uncompressedWitScript = PayToWitPubKeyHashTemplate.Instance.GenerateWitScript(null, uncompressedPubKey);
			Assert.Null(PayToWitPubKeyHashTemplate.Instance.ExtractWitScriptParameters(uncompressedWitScript));

			var scriptSig = new Script("304402206b782f095f52f12133a96c078b558458b84c925afdb620d96c5f5bbf483e28d502206206796ff45d80216b83c77bafc4e7951fdb10a5bf3e4041c0e6c0938079b22b01 2103");
			var redeem = new Script(Encoders.Hex.DecodeData("2103a65786c1a48d4167aca08cf6eb8eed081e13f45c02dc6000fd8f3bb16242579aac"));
			expected = new WitScript(new Script("304402206b782f095f52f12133a96c078b558458b84c925afdb620d96c5f5bbf483e28d502206206796ff45d80216b83c77bafc4e7951fdb10a5bf3e4041c0e6c0938079b22b01 2103 2103a65786c1a48d4167aca08cf6eb8eed081e13f45c02dc6000fd8f3bb16242579aac"));
			actual = PayToWitScriptHashTemplate.Instance.GenerateWitScript(scriptSig, redeem);
			Assert.Equal(expected, actual);
			actual = PayToWitScriptHashTemplate.Instance.GenerateWitScript(scriptSig.ToOps().ToArray(), redeem);
			Assert.Equal(expected, actual);
			var extract = PayToWitScriptHashTemplate.Instance.ExtractWitScriptParameters(actual, null);
			Assert.Equal(extract, redeem);
			extract = PayToWitScriptHashTemplate.Instance.ExtractWitScriptParameters(actual, new Key().PubKey.ScriptPubKey.WitHash);
			Assert.Null(extract);
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanParseAndGeneratePayToMultiSig()
		{
			string scriptPubKey = "1 0364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27c 0364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27d 2 OP_CHECKMULTISIG";
			var scriptPubKeyResult = PayToMultiSigTemplate.Instance.ExtractScriptPubKeyParameters(new Script(scriptPubKey));
			Assert.Equal("0364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27c", scriptPubKeyResult.PubKeys[0].ToString());
			Assert.Equal("0364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27d", scriptPubKeyResult.PubKeys[1].ToString());
			Assert.Equal(1, scriptPubKeyResult.SignatureCount);
			Assert.Equal(scriptPubKey, PayToMultiSigTemplate.Instance.GenerateScriptPubKey(1, scriptPubKeyResult.PubKeys).ToString());

			var scriptSig = "0 3044022064f45a382a15d3eb5e7fe72076eec4ef0f56fde1adfd710866e729b9e5f3383d02202720a895914c69ab49359087364f06d337a2138305fbc19e20d18da78415ea9301 3044022064f45a382a15d3eb5e7fe72076eec4ef0f56fde1adfd710866e729b9e5f3383d02202720a895914c69ab49359087364f06d337a2138305fbc19e20d18da78415ea9302";

			var result = PayToMultiSigTemplate.Instance.ExtractScriptSigParameters(new Script(scriptSig));
			Assert.Equal("3044022064f45a382a15d3eb5e7fe72076eec4ef0f56fde1adfd710866e729b9e5f3383d02202720a895914c69ab49359087364f06d337a2138305fbc19e20d18da78415ea9301", Encoders.Hex.EncodeData(result[0].ToBytes()));
			Assert.Equal("3044022064f45a382a15d3eb5e7fe72076eec4ef0f56fde1adfd710866e729b9e5f3383d02202720a895914c69ab49359087364f06d337a2138305fbc19e20d18da78415ea9302", Encoders.Hex.EncodeData(result[1].ToBytes()));

			Assert.Equal(scriptSig, PayToMultiSigTemplate.Instance.GenerateScriptSig(result).ToString());

			scriptSig = "0 0 3044022064f45a382a15d3eb5e7fe72076eec4ef0f56fde1adfd710866e729b9e5f3383d02202720a895914c69ab49359087364f06d337a2138305fbc19e20d18da78415ea9302";
			result = PayToMultiSigTemplate.Instance.ExtractScriptSigParameters(new Script(scriptSig));
			Assert.Null(result[0]);
			Assert.Equal("3044022064f45a382a15d3eb5e7fe72076eec4ef0f56fde1adfd710866e729b9e5f3383d02202720a895914c69ab49359087364f06d337a2138305fbc19e20d18da78415ea9302", Encoders.Hex.EncodeData(result[1].ToBytes()));

			var scriptSig2 = PayToMultiSigTemplate.Instance.GenerateScriptSig(result);
			Assert.Equal(scriptSig, scriptSig2.ToString());


			var sig = new TransactionSignature(Encoders.Hex.DecodeData("3044022064f45a382a15d3eb5e7fe72076eec4ef0f56fde1adfd710866e729b9e5f3383d02202720a895914c69ab49359087364f06d337a2138305fbc19e20d18da78415ea9301"));
			var actual = PayToScriptHashTemplate.Instance.GenerateScriptSig(new[] { sig, sig }, new Script(scriptPubKey));
			var expected = new Script("0 3044022064f45a382a15d3eb5e7fe72076eec4ef0f56fde1adfd710866e729b9e5f3383d02202720a895914c69ab49359087364f06d337a2138305fbc19e20d18da78415ea9301 3044022064f45a382a15d3eb5e7fe72076eec4ef0f56fde1adfd710866e729b9e5f3383d02202720a895914c69ab49359087364f06d337a2138305fbc19e20d18da78415ea9301 " + new Script(scriptPubKey).ToHex());
			Assert.Equal(expected, actual);
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void PayToMultiSigTemplateChecksSignatureCount()
		{
			var scriptPubKey = PayToMultiSigTemplate.Instance.GenerateScriptPubKey(3, Enumerable.Range(0, 5).Select(_ => new Key().PubKey).ToArray());
			var signature = new TransactionSignature(Encoders.Hex.DecodeData("3044022064f45a382a15d3eb5e7fe72076eec4ef0f56fde1adfd710866e729b9e5f3383d02202720a895914c69ab49359087364f06d337a2138305fbc19e20d18da78415ea9301"));

			var validShape = PayToMultiSigTemplate.Instance.GenerateScriptSig(Enumerable.Repeat(signature, 3));
			var undersignedShape = PayToMultiSigTemplate.Instance.GenerateScriptSig(new[] { signature });

			Assert.True(PayToMultiSigTemplate.Instance.CheckScriptSig(validShape, scriptPubKey));
			Assert.False(PayToMultiSigTemplate.Instance.CheckScriptSig(undersignedShape, scriptPubKey));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		[Obsolete]
		public void CanExtractAddressesFromScript()
		{
			var payToMultiSig = new Script("1 0364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27c 0364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27d 2 OP_CHECKMULTISIG");

			Assert.Null(payToMultiSig.GetSigner());
			var destinations = payToMultiSig.GetDestinationPublicKeys();
			Assert.Equal(2, destinations.Length);
			Assert.Equal("0364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27c", destinations[0].ToHex());
			Assert.Equal("0364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27d", destinations[1].ToHex());

			var payToScriptHash = new Script("OP_HASH160 b5b88dd9befc9236915fcdbb7fd50052df50c855 OP_EQUAL");
			Assert.NotNull(payToScriptHash.GetDestination());
			Assert.IsType<ScriptId>(payToScriptHash.GetDestination());
			Assert.Equal("b5b88dd9befc9236915fcdbb7fd50052df50c855", payToScriptHash.GetDestination().ToString());
			Assert.True(payToScriptHash.GetDestination().GetAddress(Network.Main).GetType() == typeof(BitcoinScriptAddress));

			var payToPubKeyHash = new Script("OP_DUP OP_HASH160 356facdac5f5bcae995d13e667bb5864fd1e7d59 OP_EQUALVERIFY OP_CHECKSIG");
			Assert.NotNull(payToPubKeyHash.GetDestination());
			Assert.IsType<KeyId>(payToPubKeyHash.GetDestination());
			Assert.Equal("356facdac5f5bcae995d13e667bb5864fd1e7d59", payToPubKeyHash.GetDestination().ToString());
			Assert.True(payToPubKeyHash.GetDestination().GetAddress(Network.Main).GetType() == typeof(BitcoinPubKeyAddress));

			var p2shScriptSig = new Script("0 3044022064f45a382a15d3eb5e7fe72076eec4ef0f56fde1adfd710866e729b9e5f3383d02202720a895914c69ab49359087364f06d337a2138305fbc19e20d18da78415ea9301 51210364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27c210364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27d52ae");

			Assert.NotNull(p2shScriptSig.GetSigner());
			Assert.IsType<ScriptId>(p2shScriptSig.GetSigner());
			Assert.Equal("b5b88dd9befc9236915fcdbb7fd50052df50c855", p2shScriptSig.GetSigner().ToString());

			var p2phScriptSig = new Script("3045022100af878a48aab5a71397d518ee1ae3c35267cb559240bc4a06926d65d575090e7f02202a9208e1f13683b4e450b349ae3e7bd4498d5d808f06c4b8059ea41595447af401 02a71e88db4924c7620f3b27fa748817444b6ad02cd8cea32ed3cf2deb8b5ccae7");

			Assert.NotNull(p2phScriptSig.GetSigner());
			Assert.IsType<KeyId>(p2phScriptSig.GetSigner());
			Assert.Equal("352183abbcc80a0cd7c051a28df0abbf1e80ac3e", p2phScriptSig.GetSigner().ToString());
		}


		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void P2PKHScriptSigShouldNotBeMistakenForP2SHScriptSig()
		{
			var p2pkhScriptSig = new Script("304402206e3f2f829644ffe78b56ec8d0ea3715aee66e533a8195220bdea1526dc6ed3b202205eabcae791abfea55d54f8ec4e6de1bad1f7aa90e91687e81150b411e457025701 029f4485fddb359aeed82d71dc8df2fb0e83e31601c749d468ea92c99c13c5558b");
			p2pkhScriptSig.ToString();
			var result = PayToScriptHashTemplate.Instance.ExtractScriptSigParameters(p2pkhScriptSig);

			Assert.Null(result);
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanParseAndGeneratePayToScript()
		{
			var redeem = "1 0364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27c 0364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27d 2 OP_CHECKMULTISIG";

			var scriptPubkey = "OP_HASH160 b5b88dd9befc9236915fcdbb7fd50052df50c855 OP_EQUAL";

			var scriptSig = "0 3044022064f45a382a15d3eb5e7fe72076eec4ef0f56fde1adfd710866e729b9e5f3383d02202720a895914c69ab49359087364f06d337a2138305fbc19e20d18da78415ea9301 51210364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27c210364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27d52ae";

			var pubParams = PayToScriptHashTemplate.Instance.ExtractScriptPubKeyParameters(new Script(scriptPubkey));
			Assert.Equal("b5b88dd9befc9236915fcdbb7fd50052df50c855", pubParams.ToString());
			Assert.Equal(scriptPubkey, PayToScriptHashTemplate.Instance.GenerateScriptPubKey(pubParams).ToString());
			new ScriptId(new Script());
			var sigParams = PayToScriptHashTemplate.Instance.ExtractScriptSigParameters(new Script(scriptSig));
			Assert.Equal("3044022064f45a382a15d3eb5e7fe72076eec4ef0f56fde1adfd710866e729b9e5f3383d02202720a895914c69ab49359087364f06d337a2138305fbc19e20d18da78415ea9301", Encoders.Hex.EncodeData(sigParams.GetMultisigSignatures()[0].ToBytes()));
			Assert.Equal(redeem, sigParams.RedeemScript.ToString());
			Assert.Equal(scriptSig, PayToScriptHashTemplate.Instance.GenerateScriptSig(sigParams).ToString());

			//If scriptPubKey is provided, is it verifying the provided scriptSig is coherent with it ?
			sigParams = PayToScriptHashTemplate.Instance.ExtractScriptSigParameters(new Script(scriptSig), sigParams.RedeemScript.PaymentScript);
			Assert.NotNull(sigParams);
			sigParams = PayToScriptHashTemplate.Instance.ExtractScriptSigParameters(new Script(scriptSig), new Script("OP_HASH160 b5b88dd9befc9236915fcdbb7fd50052df50c853 OP_EQUAL"));
			Assert.Null(sigParams);
			sigParams = PayToScriptHashTemplate.Instance.ExtractScriptSigParameters(new Script(scriptSig), new Script("OP_HASH160 OP_EQUAL"));
			Assert.Null(sigParams);
			///

			scriptSig = "0 0 51210364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27c210364bd4b02a752798342ed91c681a48793bb1c0853cbcd0b978c55e53485b8e27d52ae";

			sigParams = PayToScriptHashTemplate.Instance.ExtractScriptSigParameters(new Script(scriptSig));
			Assert.Null(sigParams.GetMultisigSignatures()[0]);
			var scriptSig2 = PayToScriptHashTemplate.Instance.GenerateScriptSig(sigParams);
			Assert.Equal(scriptSig2.ToString(), scriptSig);
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void MultisigScriptCanFollowBIP67()
		{
			// test vector 1
			var pk1_1 = new PubKey("02ff12471208c14bd580709cb2358d98975247d8765f92bc25eab3b2763ed605f8");
			var pk1_2 = new PubKey("02fe6f0a5a297eb38c391581c4413e084773ea23954d93f7753db7dc0adc188b2f");
			var script = PayToMultiSigTemplate.Instance.GenerateScriptPubKey(2, true, new PubKey[] { pk1_1, pk1_2 });
			var pksInScript = script.ToOps().Skip(1).Take(2).ToArray();
			Assert.Equal(pksInScript[0].PushData, pk1_2.ToBytes());
			Assert.Equal(pksInScript[1].PushData, pk1_1.ToBytes());
			var expected = Script.FromBytesUnsafe(Encoders.Hex.DecodeData("522102fe6f0a5a297eb38c391581c4413e084773ea23954d93f7753db7dc0adc188b2f2102ff12471208c14bd580709cb2358d98975247d8765f92bc25eab3b2763ed605f852ae"));
			Assert.Equal(expected, script);

			// test vector 2 (Already sorted)
			var pk2_1 = new PubKey("02632b12f4ac5b1d1b72b2a3b508c19172de44f6f46bcee50ba33f3f9291e47ed0");
			var pk2_2 = new PubKey("027735a29bae7780a9755fae7a1c4374c656ac6a69ea9f3697fda61bb99a4f3e77");
			var pk2_3 = new PubKey("02e2cc6bd5f45edd43bebe7cb9b675f0ce9ed3efe613b177588290ad188d11b404");
			script = PayToMultiSigTemplate.Instance.GenerateScriptPubKey(2, true, new PubKey[] { pk2_1, pk2_2, pk2_3 });
			expected = Script.FromBytesUnsafe(Encoders.Hex.DecodeData("522102632b12f4ac5b1d1b72b2a3b508c19172de44f6f46bcee50ba33f3f9291e47ed021027735a29bae7780a9755fae7a1c4374c656ac6a69ea9f3697fda61bb99a4f3e772102e2cc6bd5f45edd43bebe7cb9b675f0ce9ed3efe613b177588290ad188d11b40453ae"));
			Assert.Equal(expected, script);
			var scriptWithoutSort = PayToMultiSigTemplate.Instance.GenerateScriptPubKey(2, false, new PubKey[] { pk2_1, pk2_2, pk2_3 });
			Assert.Equal(script, scriptWithoutSort);
			scriptWithoutSort = PayToMultiSigTemplate.Instance.GenerateScriptPubKey(2, new PubKey[] { pk2_1, pk2_2, pk2_3 });
			Assert.Equal(script, scriptWithoutSort);

			// test vector 3
			var pk3_1 = new PubKey("030000000000000000000000000000000000004141414141414141414141414141");
			var pk3_2 = new PubKey("020000000000000000000000000000000000004141414141414141414141414141");
			var pk3_3 = new PubKey("020000000000000000000000000000000000004141414141414141414141414140");
			var pk3_4 = new PubKey("030000000000000000000000000000000000004141414141414141414141414140");
			script = PayToMultiSigTemplate.Instance.GenerateScriptPubKey(2, true, new PubKey[] { pk3_1, pk3_2, pk3_3, pk3_4 });
			expected = Script.FromBytesUnsafe(Encoders.Hex.DecodeData("522102000000000000000000000000000000000000414141414141414141414141414021020000000000000000000000000000000000004141414141414141414141414141210300000000000000000000000000000000000041414141414141414141414141402103000000000000000000000000000000000000414141414141414141414141414154ae"));
			Assert.Equal(expected, script);

			// test vector 4
			var pk4_1 = new PubKey("022df8750480ad5b26950b25c7ba79d3e37d75f640f8e5d9bcd5b150a0f85014da");
			var pk4_2 = new PubKey("03e3818b65bcc73a7d64064106a859cc1a5a728c4345ff0b641209fba0d90de6e9");
			var pk4_3 = new PubKey("021f2f6e1e50cb6a953935c3601284925decd3fd21bc445712576873fb8c6ebc18");
			script = PayToMultiSigTemplate.Instance.GenerateScriptPubKey(2, true, new PubKey[] { pk4_1, pk4_2, pk4_3 });
			expected = Script.FromBytesUnsafe(Encoders.Hex.DecodeData("5221021f2f6e1e50cb6a953935c3601284925decd3fd21bc445712576873fb8c6ebc1821022df8750480ad5b26950b25c7ba79d3e37d75f640f8e5d9bcd5b150a0f85014da2103e3818b65bcc73a7d64064106a859cc1a5a728c4345ff0b641209fba0d90de6e953ae"));
			Assert.Equal(expected, script);
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanIdentifyP2PKHScript()
		{
			var script = Script.FromHex("76a914c398efa9c392ba6013c5e04ee729755ef7f58b3288ac");

			Assert.False(script.IsScriptType(ScriptType.Witness));
			Assert.True(script.IsScriptType(ScriptType.P2PKH));
			Assert.False(script.IsScriptType(ScriptType.P2SH));
			Assert.False(script.IsScriptType(ScriptType.P2PK));
			Assert.False(script.IsScriptType(ScriptType.P2WPKH));
			Assert.False(script.IsScriptType(ScriptType.P2WSH));
			Assert.False(script.IsScriptType(ScriptType.MultiSig));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanIdentifyP2SHScript()
		{
			var script = Script.FromHex("a914e9c3dd0c07aac76179ebc76a6c78d4d67c6c160a87");

			Assert.False(script.IsScriptType(ScriptType.Witness));
			Assert.False(script.IsScriptType(ScriptType.P2PKH));
			Assert.True(script.IsScriptType(ScriptType.P2SH));
			Assert.False(script.IsScriptType(ScriptType.P2PK));
			Assert.False(script.IsScriptType(ScriptType.P2WPKH));
			Assert.False(script.IsScriptType(ScriptType.P2WSH));
			Assert.False(script.IsScriptType(ScriptType.MultiSig));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanIdentifyP2PKScript()
		{
			var script = Script.FromHex("410496b538e853519c726a2c91e61ec11600ae1390813a627c66fb8be7947be63c52da7589379515d4e0a604f8141781e62294721166bf621e73a82cbf2342c858eeac");

			Assert.False(script.IsScriptType(ScriptType.Witness));
			Assert.False(script.IsScriptType(ScriptType.P2PKH));
			Assert.False(script.IsScriptType(ScriptType.P2SH));
			Assert.True(script.IsScriptType(ScriptType.P2PK));
			Assert.False(script.IsScriptType(ScriptType.P2WPKH));
			Assert.False(script.IsScriptType(ScriptType.P2WSH));
			Assert.False(script.IsScriptType(ScriptType.MultiSig));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanIdentifyMultiSigScript()
		{
			var script = Script.FromHex("514104cc71eb30d653c0c3163990c47b976f3fb3f37cccdcbedb169a1dfef58bbfbfaff7d8a473e7e2e6d317b87bafe8bde97e3cf8f065dec022b51d11fcdd0d348ac4410461cbdcc5409fb4b4d42b51d33381354d80e550078cb532a34bfa2fcfdeb7d76519aecc62770f5b0e4ef8551946d8a540911abe3e7854a26f39f58b25c15342af52ae");

			Assert.False(script.IsScriptType(ScriptType.Witness));
			Assert.False(script.IsScriptType(ScriptType.P2PKH));
			Assert.False(script.IsScriptType(ScriptType.P2SH));
			Assert.False(script.IsScriptType(ScriptType.P2PK));
			Assert.False(script.IsScriptType(ScriptType.P2WPKH));
			Assert.False(script.IsScriptType(ScriptType.P2WSH));
			Assert.True(script.IsScriptType(ScriptType.MultiSig));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanIdentifyP2WPKHScript()
		{
			var script = Script.FromHex("0014c4e2db37553d3e55c23da2ef5f2f41eb79935849");

			Assert.True(script.IsScriptType(ScriptType.Witness));
			Assert.False(script.IsScriptType(ScriptType.P2PKH));
			Assert.False(script.IsScriptType(ScriptType.P2SH));
			Assert.False(script.IsScriptType(ScriptType.P2PK));
			Assert.True(script.IsScriptType(ScriptType.P2WPKH));
			Assert.False(script.IsScriptType(ScriptType.P2WSH));
			Assert.False(script.IsScriptType(ScriptType.MultiSig));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CanIdentifyP2WSHScript()
		{
			var script = Script.FromHex("00201965d4c2e7e7b1973b00931ed042d0bacd03c12b7dc5e06b550c31d15fec7cc1");

			Assert.True(script.IsScriptType(ScriptType.Witness));
			Assert.False(script.IsScriptType(ScriptType.P2PKH));
			Assert.False(script.IsScriptType(ScriptType.P2SH));
			Assert.False(script.IsScriptType(ScriptType.P2PK));
			Assert.False(script.IsScriptType(ScriptType.P2WPKH));
			Assert.True(script.IsScriptType(ScriptType.P2WSH));
			Assert.False(script.IsScriptType(ScriptType.MultiSig));
		}

#if HAS_SPAN
		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void bip340_test_vectors()
		{
			var VECTORS = new[]{
			(Inputs: new[] { "F9308A019258C31049344F85F89D5229B531C845836F99B08601F113BCE036F9", "0000000000000000000000000000000000000000000000000000000000000000", "E907831F80848D1069A5371B402410364BDF1C5F8307B0084C55F1CE2DCA821525F66A4A85EA8B71E482A74F382D2CE5EBEEE8FDB2172F477DF4900D310536C0" }, Expected: true),
			(Inputs: new[] { "DFF1D77F2A671C5F36183726DB2341BE58FEAE1DA2DECED843240F7B502BA659", "243F6A8885A308D313198A2E03707344A4093822299F31D0082EFA98EC4E6C89", "6896BD60EEAE296DB48A229FF71DFE071BDE413E6D43F917DC8DCF8C78DE33418906D11AC976ABCCB20B091292BFF4EA897EFCB639EA871CFA95F6DE339E4B0A"}, Expected: true),
			(Inputs: new[] { "DD308AFEC5777E13121FA72B9CC1B7CC0139715309B086C960E18FD969774EB8", "7E2D58D8B3BCDF1ABADEC7829054F90DDA9805AAB56C77333024B9D0A508B75C", "5831AAEED7B44BB74E5EAB94BA9D4294C49BCF2A60728D8B4C200F50DD313C1BAB745879A5AD954A72C45A91C3A51D3C7ADEA98D82F8481E0E1E03674A6F3FB7"}, Expected: true),
			(Inputs: new[] { "25D1DFF95105F5253C4022F628A996AD3A0D95FBF21D468A1B33F8C160D8F517", "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF", "7EB0509757E246F19449885651611CB965ECC1A187DD51B64FDA1EDC9637D5EC97582B9CB13DB3933705B32BA982AF5AF25FD78881EBB32771FC5922EFC66EA3"}, Expected: true),
			(Inputs: new[] { "D69C3509BB99E412E68B0FE8544E72837DFA30746D8BE2AA65975F29D22DC7B9", "4DF3C3F68FCC83B27E9D42C90431A72499F17875C81A599B566C9889B9696703", "00000000000000000000003B78CE563F89A0ED9414F5AA28AD0D96D6795F9C6376AFB1548AF603B3EB45C9F8207DEE1060CB71C04E80F593060B07D28308D7F4"}, Expected: true),
			(Inputs: new[] { "EEFDEA4CDB677750A420FEE807EACF21EB9898AE79B9768766E4FAA04A2D4A34", "243F6A8885A308D313198A2E03707344A4093822299F31D0082EFA98EC4E6C89", "6CFF5C3BA86C69EA4B7376F31A9BCB4F74C1976089B2D9963DA2E5543E17776969E89B4C5564D00349106B8497785DD7D1D713A8AE82B32FA79D5F7FC407D39B"}, Expected: false),
			(Inputs: new[] { "DFF1D77F2A671C5F36183726DB2341BE58FEAE1DA2DECED843240F7B502BA659", "243F6A8885A308D313198A2E03707344A4093822299F31D0082EFA98EC4E6C89", "FFF97BD5755EEEA420453A14355235D382F6472F8568A18B2F057A14602975563CC27944640AC607CD107AE10923D9EF7A73C643E166BE5EBEAFA34B1AC553E2"}, Expected: false),
			(Inputs: new[] { "DFF1D77F2A671C5F36183726DB2341BE58FEAE1DA2DECED843240F7B502BA659", "243F6A8885A308D313198A2E03707344A4093822299F31D0082EFA98EC4E6C89", "1FA62E331EDBC21C394792D2AB1100A7B432B013DF3F6FF4F99FCB33E0E1515F28890B3EDB6E7189B630448B515CE4F8622A954CFE545735AAEA5134FCCDB2BD"}, Expected: false),
			(Inputs: new[] { "DFF1D77F2A671C5F36183726DB2341BE58FEAE1DA2DECED843240F7B502BA659", "243F6A8885A308D313198A2E03707344A4093822299F31D0082EFA98EC4E6C89", "6CFF5C3BA86C69EA4B7376F31A9BCB4F74C1976089B2D9963DA2E5543E177769961764B3AA9B2FFCB6EF947B6887A226E8D7C93E00C5ED0C1834FF0D0C2E6DA6"}, Expected: false),
			(Inputs: new[] { "DFF1D77F2A671C5F36183726DB2341BE58FEAE1DA2DECED843240F7B502BA659", "243F6A8885A308D313198A2E03707344A4093822299F31D0082EFA98EC4E6C89", "0000000000000000000000000000000000000000000000000000000000000000123DDA8328AF9C23A94C1FEECFD123BA4FB73476F0D594DCB65C6425BD186051"}, Expected: false),
			(Inputs: new[] { "DFF1D77F2A671C5F36183726DB2341BE58FEAE1DA2DECED843240F7B502BA659", "243F6A8885A308D313198A2E03707344A4093822299F31D0082EFA98EC4E6C89", "00000000000000000000000000000000000000000000000000000000000000017615FBAF5AE28864013C099742DEADB4DBA87F11AC6754F93780D5A1837CF197"}, Expected: false),
			(Inputs: new[] { "DFF1D77F2A671C5F36183726DB2341BE58FEAE1DA2DECED843240F7B502BA659", "243F6A8885A308D313198A2E03707344A4093822299F31D0082EFA98EC4E6C89", "4A298DACAE57395A15D0795DDBFD1DCB564DA82B0F269BC70A74F8220429BA1D69E89B4C5564D00349106B8497785DD7D1D713A8AE82B32FA79D5F7FC407D39B"}, Expected: false),
			(Inputs: new[] { "DFF1D77F2A671C5F36183726DB2341BE58FEAE1DA2DECED843240F7B502BA659", "243F6A8885A308D313198A2E03707344A4093822299F31D0082EFA98EC4E6C89", "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFEFFFFFC2F69E89B4C5564D00349106B8497785DD7D1D713A8AE82B32FA79D5F7FC407D39B"}, Expected: false),
			(Inputs: new[] { "DFF1D77F2A671C5F36183726DB2341BE58FEAE1DA2DECED843240F7B502BA659", "243F6A8885A308D313198A2E03707344A4093822299F31D0082EFA98EC4E6C89", "6CFF5C3BA86C69EA4B7376F31A9BCB4F74C1976089B2D9963DA2E5543E177769FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFEBAAEDCE6AF48A03BBFD25E8CD0364141"}, Expected: false),
			(Inputs: new[] { "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFEFFFFFC30", "243F6A8885A308D313198A2E03707344A4093822299F31D0082EFA98EC4E6C89", "6CFF5C3BA86C69EA4B7376F31A9BCB4F74C1976089B2D9963DA2E5543E17776969E89B4C5564D00349106B8497785DD7D1D713A8AE82B32FA79D5F7FC407D39B"}, Expected: false)
			};

			foreach (var v in VECTORS)
			{
				var pubkey = Encoders.Hex.DecodeData(v.Inputs[0]);
				var msg = Encoders.Hex.DecodeData(v.Inputs[1]);
				var sig = Encoders.Hex.DecodeData(v.Inputs[2]);
				try
				{
					Assert.Equal(new TaprootPubKey(pubkey).VerifySignature(new uint256(msg), new SchnorrSignature(sig)), v.Expected);
				}
				catch (ArgumentException)
				{
					Assert.False(v.Expected);
				}
			}

			var SIGN_VECTORS = new[]{
			("0000000000000000000000000000000000000000000000000000000000000003", "F9308A019258C31049344F85F89D5229B531C845836F99B08601F113BCE036F9", "0000000000000000000000000000000000000000000000000000000000000000", "0000000000000000000000000000000000000000000000000000000000000000", "E907831F80848D1069A5371B402410364BDF1C5F8307B0084C55F1CE2DCA821525F66A4A85EA8B71E482A74F382D2CE5EBEEE8FDB2172F477DF4900D310536C0"),
			("B7E151628AED2A6ABF7158809CF4F3C762E7160F38B4DA56A784D9045190CFEF", "DFF1D77F2A671C5F36183726DB2341BE58FEAE1DA2DECED843240F7B502BA659", "0000000000000000000000000000000000000000000000000000000000000001", "243F6A8885A308D313198A2E03707344A4093822299F31D0082EFA98EC4E6C89", "6896BD60EEAE296DB48A229FF71DFE071BDE413E6D43F917DC8DCF8C78DE33418906D11AC976ABCCB20B091292BFF4EA897EFCB639EA871CFA95F6DE339E4B0A"),
			("C90FDAA22168C234C4C6628B80DC1CD129024E088A67CC74020BBEA63B14E5C9", "DD308AFEC5777E13121FA72B9CC1B7CC0139715309B086C960E18FD969774EB8", "C87AA53824B4D7AE2EB035A2B5BBBCCC080E76CDC6D1692C4B0B62D798E6D906", "7E2D58D8B3BCDF1ABADEC7829054F90DDA9805AAB56C77333024B9D0A508B75C", "5831AAEED7B44BB74E5EAB94BA9D4294C49BCF2A60728D8B4C200F50DD313C1BAB745879A5AD954A72C45A91C3A51D3C7ADEA98D82F8481E0E1E03674A6F3FB7"),
			("0B432B2677937381AEF05BB02A66ECD012773062CF3FA2549E44F58ED2401710", "25D1DFF95105F5253C4022F628A996AD3A0D95FBF21D468A1B33F8C160D8F517", "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF", "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF", "7EB0509757E246F19449885651611CB965ECC1A187DD51B64FDA1EDC9637D5EC97582B9CB13DB3933705B32BA982AF5AF25FD78881EBB32771FC5922EFC66EA3")
			};
			foreach (var v in SIGN_VECTORS)
			{
				var key = new Key(Encoders.Hex.DecodeData(v.Item1));
				var expectedpubkey = new TaprootInternalPubKey(Encoders.Hex.DecodeData(v.Item2));
				var pubkey = key.PubKey.TaprootInternalKey;
				var aux = new uint256(Encoders.Hex.DecodeData(v.Item3));
				var msg256 = new uint256(Encoders.Hex.DecodeData(v.Item4));
				var expectedSig = new SchnorrSignature(Encoders.Hex.DecodeData(v.Item5));
				Assert.Equal(expectedpubkey, pubkey);
				var sig64 = key.SignTaprootKeySpend(msg256, null, aux, TaprootSigHash.Default).SchnorrSignature;
				Assert.Equal(expectedSig.ToString(), sig64.ToString());
				// Verify those signatures for good measure.
				Assert.True(pubkey.VerifyTaproot(msg256, null, sig64));

				// Do 10 iterations where we sign with a random Merkle root to tweak,
				// and compare against the resulting tweaked keys, with random aux.
				// In iteration i=0 we tweak with empty Merkle tree.
				for (int i = 0; i < 10; ++i)
				{
					uint256 merkle_root = i is 0 ? null : RandomUtils.GetUInt256();
					var tweaked_key = pubkey.GetTaprootFullPubKey(merkle_root);
					Assert.True(tweaked_key.CheckTapTweak(pubkey, merkle_root, tweaked_key.OutputKeyParity));
					Assert.True(tweaked_key.CheckTapTweak(pubkey));
					var aux256 = RandomUtils.GetUInt256();
					sig64 = key.SignTaprootKeySpend(msg256, merkle_root, aux256, TaprootSigHash.Default).SchnorrSignature;
					Assert.True(tweaked_key.VerifySignature(msg256, sig64));
				}
			}
		}

		[Fact(Skip = "script_tests.zip download is unavailable.")]
		[Trait("UnitTest", "UnitTest")]
		// docker image gcc
		// git clone https://github.com/bitcoin/bitcoin
		// cd bitcoin
		// apt update
		// apt install -y python3 libsqlite3-dev libdb++-dev libdb-dev bsdmainutils libevent-dev libboost-dev libboost-system-dev libboost-filesystem-dev libboost-test-dev
		// ./autogen.sh
		// ./configure --with-gui=no --with-incompatible-bdb --without-miniupnpc  --disable-tests
		// make -j4
		// export TEST_DUMP_DIR=/tmp
		// python3  feature_taproot.py --dumptests
		// cd /tmp zip -r script_tests.zip *
		public async Task scripts_tests3()
		{
			await foreach (var v in GetScriptsTest3Vectors())
			{
				Log.WriteLine(v.comment);
				bool expectedSuccess = true;
				foreach (var inputData in new[] { v.success, v.failure })
				{
					if (inputData is null)
					{
						expectedSuccess = false;
						continue;
					}
					v.tx.Inputs[v.index].ScriptSig = inputData.scriptSig;
					v.tx.Inputs[v.index].WitScript = new WitScript(inputData.witness.Select(p => Encoders.Hex.DecodeData(p)).ToArray());
					TransactionValidator validator = v.tx.CreateValidator(v.prevouts.ToArray());
					validator.ScriptVerify = ParseFlag(v.flags);
					var result = validator.ValidateInput(v.index);
					if (expectedSuccess != result.Error is null)
					{
						if (expectedSuccess)
							Assert.Fail($"Expected success, but got {result.Error.Value}");
						else
							Assert.Fail("Expected failed but passed");
					}
					Assert.Equal(expectedSuccess, result.Error is null);
					expectedSuccess = false;
				}
			}
		}

		private static async IAsyncEnumerable<ScriptTest3Vector> GetScriptsTest3Vectors()
		{
			var testDataDir = Path.Combine("TestData", "script_tests");
			var testDataZip = Path.Combine(testDataDir, "script_tests.zip");
			if (!Directory.Exists(testDataDir))
				Directory.CreateDirectory(testDataDir);
			if (!File.Exists(testDataZip))
			{
				HttpClient client = new HttpClient();
				var get = await client.GetAsync("https://aois.blob.core.windows.net/public/script_tests.zip");
				File.WriteAllBytes(testDataZip, await get.Content.ReadAsByteArrayAsync());
				using var fs = File.OpenRead(testDataZip);
				var archive = new ZipArchive(fs);
				archive.ExtractToDirectory(testDataDir);
			}
			foreach (var child in new DirectoryInfo(testDataDir).GetDirectories())
			{
				foreach (var file in child.GetFiles())
				{
					var text = File.ReadAllText(file.FullName);
					text = text.Substring(0, text.Length - 2);
					yield return NBitcoin.JsonConverters.Serializer.ToObject<ScriptTest3Vector>(text, Network.Main);
				}
			}
		}

		public class ScriptTest3Vector
		{
			public class Input
			{
				public Script scriptSig { get; set; }
				public List<string> witness { get; set; }
			}
			public Transaction tx { get; set; }
			public List<TxOut> prevouts { get; set; }
			public int index { get; set; }
			public string flags { get; set; }
			public string comment { get; set; }
			public Input success { get; set; }
			public Input failure { get; set; }
		}


#endif
	}
}
