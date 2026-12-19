#if HAS_SPAN
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NBitcoin.DataEncoders;
using Newtonsoft.Json.Linq;
using Xunit;
using static NBitcoin.OpcodeType;

namespace NBitcoin.Tests
{
	[Trait("UnitTest", "UnitTest")]
	public class P521InterpreterTests
	{
		private static readonly Lazy<JArray> Vectors = new(LoadVectors);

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
			var expected = success ? (ScriptError?)null : ParseError((string)fixture["error"]!);
			var validator = tx.CreateValidator(spentOutputs);
			validator.ScriptVerify = flags;
			var actual = validator.ValidateInput(input).Error;
			Assert.True(expected == actual, $"{description}: expected {expected?.ToString() ?? "success"}, actual {actual?.ToString() ?? "success"}");
		}

		[Fact]
		public void HashstoneProfileIncludesP521AndHashcoverDoesNot()
		{
			Assert.True((ScriptVerify.Hashstone & ScriptVerify.P521) != 0);
			Assert.True((ScriptVerify.Hashstone & ScriptVerify.P2MR) != 0);
			Assert.True((ScriptVerify.Hashstone & ScriptVerify.CheckShrincs) != 0);
			Assert.False(ScriptVerify.Hashcover.HasFlag(ScriptVerify.P521));
		}

		private static JArray LoadVectors()
		{
			var path = Path.Combine(AppContext.BaseDirectory, "data", "p521", "pq_script_assets.json");
			string text = File.ReadAllText(path).Replace("\r\n", "\n");
			byte[] canonical = Encoding.UTF8.GetBytes(text);
			Assert.Equal("fd1839e57b7d592f1549859078e48fa38786fc421a043a4a903f845e994c96cf",
				Encoders.Hex.EncodeData(SHA256.HashData(canonical)));
			var vectors = JArray.Parse(text);
			Assert.Equal(49, vectors.Count);
			Assert.Equal(23, vectors.Count(x => x["success"] is not null));
			Assert.Equal(26, vectors.Count(x => x["failure"] is not null));
			return vectors;
		}

		private static ScriptVerify ParseFlags(IEnumerable<string> names) => names.Aggregate(ScriptVerify.None, (flags, name) =>
			flags | (name.Trim() switch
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
				"P521" => ScriptVerify.P521,
				_ => throw new FormatException($"Unknown verification flag '{name}'.")
			}));

		private static ScriptError ParseError(string message) => message switch
		{
			"Invalid P-521 signature size" => ScriptError.P521SigSize,
			"Invalid P-521 signature hash type" => ScriptError.P521SigHashType,
			"Invalid P-521 signature" => ScriptError.P521Sig,
			"Push value size limit exceeded" => ScriptError.PushSize,
			"Witness program hash mismatch" => ScriptError.WitnessProgramMissmatch,
			"Script evaluated without error but finished with a false/empty top stack element" => ScriptError.EvalFalse,
			"Too much signature validation relative to witness weight" => ScriptError.TapscriptValidationWeight,
			"Invalid Taproot control block size" => ScriptError.TaprootWrongControlSize,
			"Script failed an OP_CHECKSIGVERIFY operation" => ScriptError.CheckSigVerify,
			"Script failed an OP_CHECKSHRINCSVERIFY operation" => ScriptError.CheckShrincsVerify,
			_ => throw new FormatException($"Unknown script error '{message}'.")
		};
	}
}
#endif
