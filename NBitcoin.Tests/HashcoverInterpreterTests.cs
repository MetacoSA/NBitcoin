#if HAS_SPAN
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NBitcoin.Crypto;
using NBitcoin.DataEncoders;
using Newtonsoft.Json.Linq;
using Xunit;
using static NBitcoin.OpcodeType;

namespace NBitcoin.Tests
{
	[Trait("UnitTest", "UnitTest")]
	public class HashcoverInterpreterTests
	{
		private const ScriptVerify Activation = ScriptVerify.P2MR | ScriptVerify.CheckShrincs;
		private static readonly Lazy<JArray> Vectors = new(LoadVectors);
		private static readonly ScriptVerify[] Deployments = [ScriptVerify.None, ScriptVerify.P2MR, ScriptVerify.CheckShrincs, Activation];

		public static IEnumerable<object[]> GetVectors() =>
			Vectors.Value.Select((vector, index) => new object[] { index, (string)vector["comment"]! });

		[Theory]
		[MemberData(nameof(GetVectors))]
		public void ReferenceVector(int index, string description)
		{
			var fixture = Vectors.Value[index]!;
			var tx = Transaction.Parse((string)fixture["tx"]!, Network.RegTest);
			var spentOutputs = fixture["prevouts"]!.Values<string>().Select(encoded =>
			{
				var output = new TxOut();
				output.FromBytes(Encoders.Hex.DecodeData(encoded));
				return output;
			}).ToArray();
			int input = (int)fixture["index"]!;
			bool success = fixture["success"] is not null;
			var spend = (fixture["success"] ?? fixture["failure"])!;
			tx.Inputs[input].ScriptSig = new Script(Encoders.Hex.DecodeData((string)spend["scriptSig"]!));
			tx.Inputs[input].WitScript = new WitScript(spend["witness"]!.Values<string>().Select(Encoders.Hex.DecodeData));
			var flags = ParseFlags(((string)fixture["flags"]!).Split(','));
			var requires = ParseFlags(fixture["requires"]!.Values<string>());
			var expected = success ? (ScriptError?)null : ParseError((string)fixture["error"]!);
			var validator = tx.CreateValidator(spentOutputs);

			void Validate(ScriptVerify candidate)
			{
				validator.ScriptVerify = candidate;
				var actual = validator.ValidateInput(input).Error;
				Assert.True(expected == actual, $"{description} ({candidate}): expected {expected?.ToString() ?? "success"}, actual {actual?.ToString() ?? "success"}");
			}

			Validate(flags);
			foreach (var deployment in Deployments)
			{
				var candidate = (flags & ~Activation) | deployment;
				if (candidate != flags &&
					(success ? (candidate & flags) == candidate : (candidate & requires) == requires))
					Validate(candidate);
			}
		}

		[Theory]
		[InlineData(OP_CHECKSHRINCS)]
		[InlineData(OP_CHECKSHRINCSVERIFY)]
		[InlineData(OP_CHECKSHRINCSADD)]
		public void ShrincsOpcodesRemainUnknownBeforeActivationAndOutsideTapscript(OpcodeType opcode)
		{
			var script = new Script(opcode);
			Assert.Equal(script, new Script(script.ToString()));
			Assert.Equal(opcode.ToString(), script.ToString());

			var (tx, spent) = NativeP2MR(script, []);
			Assert.Equal(ScriptError.DiscourageUpgradableWitnessProgram, Validate(tx, spent, ScriptVerify.Standard));
			Assert.Null(Validate(tx, spent, ScriptVerify.Consensus));
			Assert.Null(Validate(tx, spent, ScriptVerify.Consensus | ScriptVerify.P2MR));
			Assert.Equal(ScriptError.DiscourageOpSuccess, Validate(tx, spent, ScriptVerify.Standard | ScriptVerify.P2MR));
			Assert.Equal(ScriptError.InvalidStackOperation, Validate(tx, spent, ScriptVerify.Hashcover));

			tx.Inputs[0].WitScript = new WitScript([script.ToBytes()]);
			spent.ScriptPubKey = script.WitHash.ScriptPubKey;
			Assert.Equal(ScriptError.BadOpCode, Validate(tx, spent, ScriptVerify.Hashcover));

			tx.Inputs[0].WitScript = WitScript.Empty;
			spent.ScriptPubKey = script;
			Assert.Equal(ScriptError.BadOpCode, Validate(tx, spent, ScriptVerify.Hashcover));
		}

		[Fact]
		public void P2MRRequiresNativeWitnessAndExecutesEvenAtDepthZero()
		{
			var (tx, spent) = NativeP2MR(new Script(OP_RETURN), []);
			Assert.Equal(ScriptError.OpReturn, Validate(tx, spent, ScriptVerify.Consensus | ScriptVerify.P2MR));
			Assert.Equal(ScriptError.OpReturn, Validate(tx, spent, ScriptVerify.ShrincsnetHashcover));

			var redeem = spent.ScriptPubKey;
			spent.ScriptPubKey = redeem.Hash.ScriptPubKey;
			tx.Inputs[0].ScriptSig = new Script(Op.GetPushOp(redeem.ToBytes()));
			Assert.Null(Validate(tx, spent, ScriptVerify.Consensus | Activation));
			Assert.Equal(ScriptError.DiscourageUpgradableWitnessProgram, Validate(tx, spent, ScriptVerify.Hashcover));
		}

		[Fact]
		public void PrescanIgnoresPushedBytesAndAppliesOpSuccessBeforeLimits()
		{
			var fake = new Script(Op.GetPushOp(new byte[] { 0xd2 }), OP_DROP, OP_DROP, OP_TRUE);
			var (tx, spent) = NativeP2MR(fake, [new byte[521]]);
			Assert.Equal(ScriptError.PushSize, Validate(tx, spent, ScriptVerify.Hashcover));

			var earlySuccess = new Script(new byte[] { 0xd2, 0x50, 0x4c });
			(tx, spent) = NativeP2MR(earlySuccess, [new byte[6001]]);
			Assert.Null(Validate(tx, spent, ScriptVerify.Consensus | Activation));
			Assert.Equal(ScriptError.DiscourageOpSuccess, Validate(tx, spent, ScriptVerify.Hashcover));

			var malformed = new Script(new byte[] { 0x4c, 0xff, 0x50, 0xd2 });
			(tx, spent) = NativeP2MR(malformed, []);
			Assert.Equal(ScriptError.BadOpCode, Validate(tx, spent, ScriptVerify.Hashcover));
		}

		[Fact]
		public void ShrincsnetProfileMatchesItsLargeElementRules()
		{
			var data = Enumerable.Repeat((byte)0xab, 600).ToArray();
			Op[] prefix = [OP_FALSE, OP_IF, OP_CHECKSHRINCS, OP_ENDIF];
			var copy = new Script(prefix.Concat(new Op[] { OP_DUP, OP_EQUAL }));
			var (tx, spent) = NativeP2MR(copy, [data]);
			Assert.Null(Validate(tx, spent, ScriptVerify.Hashcover));
			Assert.Equal(ScriptError.LargeElement, Validate(tx, spent, ScriptVerify.ShrincsnetHashcover));

			var push = new Script(prefix.Concat(new Op[] { Op.GetPushOp(data), OP_DROP, OP_TRUE }));
			(tx, spent) = NativeP2MR(push, []);
			Assert.Null(Validate(tx, spent, ScriptVerify.Hashcover));
			Assert.Equal(ScriptError.PushSize, Validate(tx, spent, ScriptVerify.ShrincsnetHashcover));

			var final = new Script(prefix);
			(tx, spent) = NativeP2MR(final, [data]);
			Assert.Null(Validate(tx, spent, ScriptVerify.Hashcover));
			Assert.Equal(ScriptError.LargeElement, Validate(tx, spent, ScriptVerify.ShrincsnetHashcover));

			var move = new Script(prefix.Concat(new Op[] { OP_TOALTSTACK, OP_FROMALTSTACK, OP_DROP, OP_TRUE }));
			(tx, spent) = NativeP2MR(move, [new byte[6001]]);
			Assert.Equal(ScriptError.PushSize, Validate(tx, spent, ScriptVerify.Hashcover));
			Assert.Null(Validate(tx, spent, ScriptVerify.ShrincsnetHashcover));
		}

		[Fact]
		public void ShrincsCodeSeparatorCommitsToOpcodeIndexAndSinglePrevoutCanBeSuppliedDirectly()
		{
			using var key = ShrincsPrivateKey.FromSeed(new byte[48], depth: 1);
			var script = new Script(Op.GetPushOp(new byte[32]), OP_DROP, OP_CODESEPARATOR,
				Op.GetPushOp(key.PubKey.ToBytes()), OP_CHECKSHRINCS);
			var (tx, spent) = NativeP2MR(script, []);
			byte[] annex = [0x50, 0x01, 0x02];
			var data = new TaprootExecutionData(0, new TapScript(script, TapLeafVersion.C0).LeafHash)
			{
				CodeseparatorPosition = 2,
				AnnexHash = new uint256(Hashes.SHA256([3, .. annex])),
			};
			var signed = ShrincsTransactionSignature.Sign(key, tx, tx.PrecomputeTransactionData([spent]), data, new FirstLeaf());
			tx.Inputs[0].WitScript = new WitScript([signed.ToBytes(), script.ToBytes(), new byte[] { 0xc1 }, annex]);
			var context = new ScriptEvaluationContext { ScriptVerify = ScriptVerify.ShrincsnetHashcover };
			Assert.True(context.VerifyScript(Script.Empty, tx, 0, spent), context.Error.ToString());
			Assert.Equal(2U, context.ExecutionData.CodeseparatorPosition);
			Assert.Equal(data.AnnexHash, context.ExecutionData.AnnexHash);

			tx.Inputs[0].WitScript = new WitScript([signed.ToBytes(), script.ToBytes(), new byte[] { 0xc1 }]);
			Assert.False(context.VerifyScript(Script.Empty, tx, 0, spent));
			Assert.Equal(ScriptError.ShrincsSig, context.Error);
			Assert.Null(context.ExecutionData.AnnexHash);

			tx.Inputs.Add(new TxIn(new OutPoint(uint256.One, 1)));
			Assert.False(context.VerifyScript(Script.Empty, tx, 0, spent));
			Assert.Equal(ScriptError.MissingSpentOutputs, context.Error);
		}

		[Fact]
		public void RelayPolicySeparatesReferenceAndDeployedWitnessLimits()
		{
			var script = new Script(OP_FALSE, OP_IF, OP_CHECKSHRINCS, OP_ENDIF, OP_DROP, OP_TRUE);
			var (tx, spent) = NativeP2MR(script, [new byte[80]]);
			Assert.True(Policy.HashcoverWitnessPolicy.IsStandard(spent.ScriptPubKey, tx.Inputs[0].WitScript, ScriptVerify.Hashcover));
			tx.Inputs[0].WitScript = new WitScript([new byte[81], script.ToBytes(), new byte[] { 0xc1 }]);
			Assert.False(Policy.HashcoverWitnessPolicy.IsStandard(spent.ScriptPubKey, tx.Inputs[0].WitScript, ScriptVerify.Hashcover));
			Assert.True(Policy.HashcoverWitnessPolicy.IsStandard(spent.ScriptPubKey, tx.Inputs[0].WitScript, ScriptVerify.ShrincsnetHashcover));

			tx.Inputs[0].WitScript = new WitScript([new byte[5778], script.ToBytes(), new byte[] { 0xc1 }]);
			Assert.True(Policy.HashcoverWitnessPolicy.IsStandard(spent.ScriptPubKey, tx.Inputs[0].WitScript, ScriptVerify.ShrincsnetHashcover));
			tx.Inputs[0].WitScript = new WitScript([new byte[5779], script.ToBytes(), new byte[] { 0xc1 }]);
			Assert.False(Policy.HashcoverWitnessPolicy.IsStandard(spent.ScriptPubKey, tx.Inputs[0].WitScript, ScriptVerify.ShrincsnetHashcover));
			tx.Inputs[0].WitScript = new WitScript([new byte[80], script.ToBytes(), new byte[] { 0xc1 }, new byte[] { 0x50 }]);
			Assert.False(Policy.HashcoverWitnessPolicy.IsStandard(spent.ScriptPubKey, tx.Inputs[0].WitScript, ScriptVerify.ShrincsnetHashcover));

			var fake = new Script(Op.GetPushOp(new byte[] { 0xd2 }), OP_DROP, OP_DROP, OP_TRUE);
			(tx, spent) = NativeP2MR(fake, [new byte[81]]);
			Assert.False(Policy.HashcoverWitnessPolicy.IsStandard(spent.ScriptPubKey, tx.Inputs[0].WitScript, ScriptVerify.ShrincsnetHashcover));
			using var key = new Key();
			var taproot = key.PubKey.TaprootInternalKey.GetTaprootFullPubKey().ScriptPubKey;
			Assert.True(Policy.HashcoverWitnessPolicy.IsStandard(taproot, new WitScript([new byte[64]]), ScriptVerify.Hashcover));
			Assert.False(Policy.HashcoverWitnessPolicy.IsStandard(taproot, new WitScript([new byte[64], new byte[] { 0x50 }]), ScriptVerify.Hashcover));
		}

		private sealed class FirstLeaf : IShrincsState
		{
			public int? ReserveLeaf(ShrincsPublicKey publicKey, int leafCount) => 0;
		}

		private static (Transaction Tx, TxOut Spent) NativeP2MR(Script script, byte[][] initial)
		{
			var leaf = new TapScript(script, TapLeafVersion.C0);
			var spent = new TxOut(Money.Satoshis(100_000), PayToP2MRTemplate.Instance.GenerateScriptPubKey(leaf.LeafHash));
			var tx = Network.RegTest.CreateTransaction();
			tx.Inputs.Add(new TxIn(new OutPoint(uint256.One, 0)));
			tx.Inputs[0].WitScript = new WitScript([.. initial, script.ToBytes(), new byte[] { 0xc1 }]);
			tx.Outputs.Add(Money.Satoshis(90_000), new Script(OP_TRUE));
			return (tx, spent);
		}

		private static ScriptError? Validate(Transaction tx, TxOut spent, ScriptVerify flags)
		{
			var validator = tx.CreateValidator([spent]);
			validator.ScriptVerify = flags;
			return validator.ValidateInput(0).Error;
		}

		private static JArray LoadVectors()
		{
			var path = Path.Combine(AppContext.BaseDirectory, "data", "hashcover", "pq_script_assets.json.gz");
			using var file = File.OpenRead(path);
			using var gzip = new GZipStream(file, CompressionMode.Decompress);
			using var raw = new MemoryStream();
			gzip.CopyTo(raw);
			Assert.Equal("0374e53734064933ae10211b383f603b7fb5424608deaf12423e7352bb221868",
				Encoders.Hex.EncodeData(System.Security.Cryptography.SHA256.HashData(raw.GetBuffer().AsSpan(0, checked((int)raw.Length)))));
			raw.Position = 0;
			using var reader = new StreamReader(raw);
			var vectors = JArray.Parse(reader.ReadToEnd());
			Assert.Equal(90, vectors.Count);
			Assert.Equal(53, vectors.Count(x => x["success"] is not null));
			Assert.Equal(37, vectors.Count(x => x["failure"] is not null));
			return vectors;
		}

		private static ScriptVerify ParseFlags(IEnumerable<string?> names) => names.Aggregate(ScriptVerify.None, (flags, name) =>
			flags | (name switch
			{
				"P2SH" => ScriptVerify.P2SH,
				"DERSIG" => ScriptVerify.DerSig,
				"CHECKLOCKTIMEVERIFY" => ScriptVerify.CheckLockTimeVerify,
				"CHECKSEQUENCEVERIFY" => ScriptVerify.CheckSequenceVerify,
				"WITNESS" => ScriptVerify.Witness,
				"NULLDUMMY" => ScriptVerify.NullDummy,
				"TAPROOT" => ScriptVerify.Taproot,
				"P2MR" => ScriptVerify.P2MR,
				"CHECKSHRINCS" => ScriptVerify.CheckShrincs,
				_ => throw new FormatException($"Unknown verification flag '{name}'."),
			}));

		private static ScriptError ParseError(string message) => message switch
		{
			"Invalid SHRINCS signature" => ScriptError.ShrincsSig,
			"Push value size limit exceeded" => ScriptError.PushSize,
			"Witness program hash mismatch" => ScriptError.WitnessProgramMissmatch,
			"Invalid Schnorr signature" => ScriptError.SchnorrSig,
			"Script evaluated without error but finished with a false/empty top stack element" => ScriptError.EvalFalse,
			"Invalid SHRINCS signature size" => ScriptError.ShrincsSigSize,
			"Too much signature validation relative to witness weight" => ScriptError.TapscriptValidationWeight,
			"Invalid Taproot control block size" => ScriptError.TaprootWrongControlSize,
			"Invalid SHRINCS signature hash type" => ScriptError.ShrincsSigHashtype,
			"Empty public key in tapscript" => ScriptError.PubKeyType,
			"The lowest bit of the first byte of a P2MR control block must be set" => ScriptError.P2MRControlBit,
			"Stack size limit exceeded" => ScriptError.StackSize,
			"Stack size must be exactly one after execution" => ScriptError.CleanStack,
			"Script failed an OP_CHECKSHRINCSVERIFY operation" => ScriptError.CheckShrincsVerify,
			_ => throw new FormatException($"Unknown script error '{message}'."),
		};
	}
}
#endif
