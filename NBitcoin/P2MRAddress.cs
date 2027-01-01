#nullable enable
using System;
using System.Diagnostics.CodeAnalysis;

namespace NBitcoin
{
	public sealed class BitcoinP2MRAddress : BitcoinAddress, IBech32Data
	{
		public BitcoinP2MRAddress(uint256 merkleRoot, Network network)
			: base(Network.CreateBech32(Bech32Type.P2MR_ADDRESS, (merkleRoot ?? throw new ArgumentNullException(nameof(merkleRoot))).ToBytes(), 2, network), network)
		{
			MerkleRoot = merkleRoot;
		}

		internal BitcoinP2MRAddress(string bech32, byte[] program, Network network) : base(bech32, network)
		{
			MerkleRoot = new uint256(program);
		}

		public uint256 MerkleRoot { get; }
		public Bech32Type Type => Bech32Type.P2MR_ADDRESS;

		public static new BitcoinP2MRAddress Create(string bech32, Network expectedNetwork)
		{
			if (expectedNetwork is null)
				throw new ArgumentNullException(nameof(expectedNetwork));
			return expectedNetwork.Parse<BitcoinP2MRAddress>(bech32);
		}

		public static BitcoinP2MRAddress? FromScriptPubKey(Script scriptPubKey, Network network) =>
			TryGetMerkleRoot(scriptPubKey, out var merkleRoot) ? new BitcoinP2MRAddress(merkleRoot, network) : null;

		public static bool TryGetMerkleRoot(Script scriptPubKey, [NotNullWhen(true)] out uint256? merkleRoot)
		{
			if (scriptPubKey is null)
				throw new ArgumentNullException(nameof(scriptPubKey));
			var program = scriptPubKey.ToBytes(true);
			if (program.Length == 34 && program[0] == (byte)OpcodeType.OP_2 && program[1] == 32)
			{
				merkleRoot = new uint256(program, 2, 32);
				return true;
			}
			merkleRoot = null;
			return false;
		}

		protected override Script GeneratePaymentScript() => PayToP2MRTemplate.Instance.GenerateScriptPubKey(MerkleRoot);
	}

	public sealed class P2MRId : IAddressableDestination, IEquatable<P2MRId>
	{
		public P2MRId(uint256 merkleRoot)
		{
			MerkleRoot = merkleRoot ?? throw new ArgumentNullException(nameof(merkleRoot));
		}

		public uint256 MerkleRoot { get; }
		public Script ScriptPubKey => PayToP2MRTemplate.Instance.GenerateScriptPubKey(MerkleRoot);
		public BitcoinAddress GetAddress(Network network) => new BitcoinP2MRAddress(MerkleRoot, network);
		public bool IsSupported(Network network) => network.GetBech32Encoder(Bech32Type.P2MR_ADDRESS, false) is not null;
		public bool Equals(P2MRId? other) => other is not null && MerkleRoot == other.MerkleRoot;
		public override bool Equals(object? obj) => Equals(obj as P2MRId);
		public override int GetHashCode() => MerkleRoot.GetHashCode();
	}

	public sealed class PayToP2MRTemplate : ScriptTemplate
	{
		public static PayToP2MRTemplate Instance { get; } = new PayToP2MRTemplate();

		public Script GenerateScriptPubKey(uint256 merkleRoot) =>
			PayToWitTemplate.Instance.GenerateScriptPubKey(OpcodeType.OP_2, (merkleRoot ?? throw new ArgumentNullException(nameof(merkleRoot))).ToBytes());

		public P2MRId? ExtractScriptPubKeyParameters(Script scriptPubKey) =>
			BitcoinP2MRAddress.TryGetMerkleRoot(scriptPubKey, out var root) ? new P2MRId(root) : null;

		public override bool CheckScriptPubKey(Script scriptPubKey) => BitcoinP2MRAddress.TryGetMerkleRoot(scriptPubKey, out _);
		public override bool CheckScriptSig(Script scriptSig, Script? scriptPubKey) => PayToWitTemplate.Instance.CheckScriptSig(scriptSig, scriptPubKey);

		protected override bool CheckScriptPubKeyCore(Script scriptPubKey, Op[] scriptPubKeyOps) => CheckScriptPubKey(scriptPubKey);
		protected override bool CheckScriptSigCore(Script scriptSig, Op[] scriptSigOps, Script? scriptPubKey, Op[]? scriptPubKeyOps) =>
			CheckScriptSig(scriptSig, scriptPubKey);
	}
}
