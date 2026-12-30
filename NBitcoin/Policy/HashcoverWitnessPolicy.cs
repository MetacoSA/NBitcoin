#if HAS_SPAN
#nullable enable
using System;
using NBitcoin.Crypto;
using static NBitcoin.TaprootConstants;

namespace NBitcoin.Policy
{
	public static class HashcoverWitnessPolicy
	{
		private const int StandardItemLimit = 80;

		/// <summary>Checks relay witness limits for native P2MR and Taproot spends under a Hashcover profile.</summary>
		/// <remarks>Also validate the input's scripts and the transaction's remaining relay rules.</remarks>
		public static bool IsStandard(Script scriptPubKey, WitScript witness, ScriptVerify profile)
		{
			if (scriptPubKey is null)
				throw new ArgumentNullException(nameof(scriptPubKey));
			if (witness is null)
				throw new ArgumentNullException(nameof(witness));
			return Check(scriptPubKey, witness, profile) is null;
		}

		internal static bool AppliesTo(Script scriptPubKey, ScriptVerify profile)
		{
			if ((profile & ScriptVerify.Witness) == 0)
				return false;
			const ScriptVerify taprootTypes = ScriptVerify.CheckShrincs | ScriptVerify.P521 | ScriptVerify.TapscriptC2;
			return ((profile & ScriptVerify.P2MR) != 0 && PayToP2MRTemplate.Instance.CheckScriptPubKey(scriptPubKey)) ||
				((profile & ScriptVerify.Taproot) != 0 && (profile & taprootTypes) != 0 &&
				 PayToTaprootTemplate.Instance.CheckScriptPubKey(scriptPubKey));
		}

		internal static string? Check(Script scriptPubKey, WitScript witness, ScriptVerify profile)
		{
			bool p2mr = PayToP2MRTemplate.Instance.CheckScriptPubKey(scriptPubKey);
			if ((profile & ScriptVerify.Witness) == 0 || (p2mr ? (profile & ScriptVerify.P2MR) == 0
				: (profile & ScriptVerify.Taproot) == 0 || !PayToTaprootTemplate.Instance.CheckScriptPubKey(scriptPubKey)))
				return "No active Hashcover witness program for this output";
			if (witness.PushCount == 0)
				return "Empty script path witness";
			if (witness.PushCount == 1)
				return p2mr ? "P2MR requires a script path witness" : null;

			var control = witness.GetUnsafePush(witness.PushCount - 1);
			if (control.Length == 0)
				return "Empty script path control block";
			if (control[0] == TAPROOT_LEAF_ANNEX && (!p2mr || witness.PushCount >= 3))
				return "Witness annexes are nonstandard";
			var version = (TapLeafVersion)(control[0] & TAPROOT_LEAF_MASK);
			bool c2 = version == TapLeafVersion.C2 && (profile & ScriptVerify.TapscriptC2) != 0;
			if (!c2 && version != TapLeafVersion.C0)
				return "Nonstandard leaf version";
			if (p2mr)
			{
				if (!P2MRControlBlock.TryParse(control, out _))
					return "Nonstandard P2MR control block or leaf version";
			}
			else if (control.Length < TAPROOT_CONTROL_BASE_SIZE || control.Length > TAPROOT_CONTROL_MAX_SIZE ||
				(control.Length - TAPROOT_CONTROL_BASE_SIZE) % TAPROOT_CONTROL_NODE_SIZE != 0)
			{
				return "Nonstandard Taproot control block or leaf version";
			}

			const ScriptVerify relaxedShrincsRelay = ScriptVerify.CheckShrincs | ScriptVerify.RestrictLargeTapscriptElements;
			int limit = StandardItemLimit;
			var script = Script.FromBytesUnsafe(witness.GetUnsafePush(witness.PushCount - 2));
			bool hasShrincs = false;
			bool hasP521 = false;
			bool after66 = false;
			foreach (var opcode in script.ToOps())
			{
				if (opcode.IsInvalid && opcode.Code <= OpcodeType.OP_PUSHDATA4)
					break;
				if (ScriptEvaluationContext.IsCheckShrincs(opcode.Code))
				{
					hasShrincs = true;
					after66 = false;
					continue;
				}
				if (after66 && (opcode.Code == OpcodeType.OP_CHECKSIG ||
					opcode.Code == OpcodeType.OP_CHECKSIGVERIFY || opcode.Code == OpcodeType.OP_CHECKSIGADD))
					hasP521 = true;
				after66 = opcode.Code <= OpcodeType.OP_PUSHDATA4 && opcode.PushData is { Length: P521PublicKey.Size };
			}
			bool hashstone = (profile & (ScriptVerify.CheckShrincs | ScriptVerify.P521)) ==
				(ScriptVerify.CheckShrincs | ScriptVerify.P521);
			bool relaxShrincs = hasShrincs &&
				((profile & relaxedShrincsRelay) == relaxedShrincsRelay || hashstone);
			if (c2 || relaxShrincs)
				limit = ShrincsPublicKey.StatelessSignatureSize + 1;
			else if (hasP521 && (profile & ScriptVerify.P521) != 0)
				limit = P521PublicKey.SignatureSize + 1;
			for (int i = 0; i < witness.PushCount - 2; i++)
			{
				if (witness.GetUnsafePush(i).Length > limit)
					return "Nonstandard tapscript witness stack element size";
			}
			return null;
		}
	}
}
#endif
