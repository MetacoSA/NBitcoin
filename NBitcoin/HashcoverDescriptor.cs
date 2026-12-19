#nullable enable
#if HAS_SPAN
using System;
using System.Globalization;
using NBitcoin.Crypto;
using NBitcoin.DataEncoders;
using NBitcoin.WalletPolicies;

namespace NBitcoin
{
	/// <summary>Experimental watch-only descriptor for a Hashcover P2MR tree.</summary>
	public sealed class HashcoverDescriptor
	{
		private readonly Func<int, P2MRSpendInfo> derive;
		private readonly string expression;

		private HashcoverDescriptor(string expression, Func<int, P2MRSpendInfo> derive, bool isRanged)
		{
			this.expression = expression;
			this.derive = derive;
			IsRanged = isRanged;
		}

		public bool IsRanged { get; }

		public static HashcoverDescriptor CreateTaggedWallet(ExtPubKey branchKey, ShrincsPublicKey shrincsKey, Network network)
		{
			if (branchKey is null)
				throw new ArgumentNullException(nameof(branchKey));
			if (shrincsKey is null)
				throw new ArgumentNullException(nameof(shrincsKey));
			if (network is null)
				throw new ArgumentNullException(nameof(network));
			string key = branchKey.GetWif(network) + "/*";
			string shrincs = Encoders.Hex.EncodeData(shrincsKey.ToBytes());
			return Parse($"mr({{pk({key}),tagged_shrincs({key},{shrincs})}})", network, requireChecksum: false);
		}

		public static HashcoverDescriptor Parse(string descriptor, Network network, bool requireChecksum = true)
		{
			if (descriptor is null)
				throw new ArgumentNullException(nameof(descriptor));
			if (network is null)
				throw new ArgumentNullException(nameof(network));
			if (descriptor.Length > 1_000_000)
				throw new FormatException("P2MR descriptor exceeds the maximum length.");

			int separator = descriptor.IndexOf('#');
			string expression = separator == -1 ? descriptor : descriptor.Substring(0, separator);
			string checksum = Miniscript.GetCheckSum(expression);
			if (checksum.Length == 0 || (separator == -1 ? requireChecksum : descriptor.Substring(separator + 1) != checksum))
				throw new FormatException("Invalid or missing descriptor checksum.");

			var parser = new Parser(expression, network);
			var derive = parser.Parse();
			return new HashcoverDescriptor(expression, derive, parser.IsRanged);
		}

		public P2MRSpendInfo Derive(int index = 0)
		{
			if (index < 0)
				throw new ArgumentOutOfRangeException(nameof(index));
			return derive(index);
		}

		public override string ToString() => Miniscript.AddChecksum(expression);

		private static P2MRSpendInfo ScriptLeaf(Script script, TapLeafVersion version = TapLeafVersion.C0) =>
			P2MRSpendInfo.FromLeaf(new TapScript(script, version));

		private sealed class Parser
		{
			private readonly string input;
			private readonly Network network;
			private int position;

			public Parser(string input, Network network)
			{
				this.input = input;
				this.network = network;
			}

			public bool IsRanged { get; private set; }

			public Func<int, P2MRSpendInfo> Parse()
			{
				string outer = Token('(');
				if (outer != "mr" && outer != "p2mr")
					throw new FormatException("Expected a P2MR descriptor.");
				Expect('(');
				var derive = ReadTree(0);
				Expect(')');
				if (position != input.Length)
					throw new FormatException("Unexpected data after P2MR descriptor.");
				return derive;
			}

			private Func<int, P2MRSpendInfo> ReadTree(int depth)
			{
				if (depth > P2MRControlBlock.MaxDepth)
					throw new FormatException("A P2MR tree cannot exceed 128 levels.");
				if (Consume('{'))
				{
					var left = ReadTree(depth + 1);
					Expect(',');
					var right = ReadTree(depth + 1);
					Expect('}');
					return index => P2MRSpendInfo.Combine(left(index), right(index));
				}

				var kind = Token('(');
				Expect('(');
				var leaf = ReadLeaf(kind);
				Expect(')');
				return leaf;
			}

			private Func<int, P2MRSpendInfo> ReadLeaf(string kind)
			{
				switch (kind)
				{
					case "raw":
						var script = new Script(Encoders.Hex.DecodeData(Token(',', ')')));
						var version = TapLeafVersion.C0;
						if (Consume(','))
						{
							string hex = Token(')');
							if (hex.Length != 2 || !byte.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out byte value) || (value & 1) != 0)
								throw new FormatException("Invalid P2MR leaf version.");
							version = (TapLeafVersion)value;
						}
						var raw = ScriptLeaf(script, version);
						return _ => raw;
					case "hidden":
						var hidden = P2MRSpendInfo.FromHiddenNode(new uint256(DecodeFixed(Token(')'), 32)));
						return _ => hidden;
					case "pk":
						var key = ReadSchnorrKey(Token(')'));
						return index => ScriptLeaf(new Script(Op.GetPushOp(key(index).ToBytes()), OpcodeType.OP_CHECKSIG));
					case "shrincs":
						var shrincs = DecodeFixed(Token(')'), ShrincsPublicKey.Size);
						var plain = ScriptLeaf(new Script(Op.GetPushOp(shrincs), OpcodeType.OP_CHECKSHRINCS));
						return _ => plain;
					case "p521":
						var p521 = new P521PublicKey(DecodeFixed(Token(')'), P521PublicKey.Size));
						var p521Leaf = ScriptLeaf(new Script(Op.GetPushOp(p521.ToBytes()), OpcodeType.OP_CHECKSIG));
						return _ => p521Leaf;
					case "tagged_shrincs":
						var deriveKey = ReadExtendedKey(Token(','));
						Expect(',');
						var pq = DecodeFixed(Token(')'), ShrincsPublicKey.Size);
						return index => ScriptLeaf(new Script(Op.GetPushOp(Hashes.SHA256(deriveKey(index).ChainCode)),
							OpcodeType.OP_DROP, Op.GetPushOp(pq), OpcodeType.OP_CHECKSHRINCS));
					default:
						throw new FormatException("Unsupported P2MR descriptor leaf.");
				}
			}

			private Func<int, TaprootInternalPubKey> ReadSchnorrKey(string key)
			{
				if (key.Length == 64)
				{
					var xOnly = TaprootInternalPubKey.Parse(key);
					return _ => xOnly;
				}
				if (key.Length == 66)
				{
					var compressed = new PubKey(key).TaprootInternalKey;
					return _ => compressed;
				}
				var extended = ReadExtendedKey(key);
				return index => extended(index).PubKey.TaprootInternalKey;
			}

			private Func<int, ExtPubKey> ReadExtendedKey(string text)
			{
				if (text.StartsWith("[", StringComparison.Ordinal))
				{
					int end = text.IndexOf(']');
					if (end < 0)
						throw new FormatException("Unterminated key origin.");
					RootedKeyPath.Parse(text.Substring(1, end - 1));
					text = text.Substring(end + 1);
				}

				var components = text.Split('/');
				var key = new BitcoinExtPubKey(components[0], network).ExtPubKey;
				for (int i = 1; i < components.Length; i++)
				{
					var component = components[i];
					if (component == "*" && i == components.Length - 1)
					{
						if (key.Depth == byte.MaxValue)
							throw new FormatException("Extended public key cannot derive past depth 255.");
						IsRanged = true;
						return index => key.Derive((uint)index);
					}
					if (key.Depth == byte.MaxValue || !int.TryParse(component, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
						throw new FormatException("Expected an unhardened extended key path.");
					key = key.Derive((uint)index);
				}
				return _ => key;
			}

			private static byte[] DecodeFixed(string hex, int size)
			{
				if (hex.Length != 2 * size)
					throw new FormatException("Incorrect hex field length.");
				return Encoders.Hex.DecodeData(hex);
			}

			private string Token(params char[] delimiters)
			{
				int start = position;
				int end = input.IndexOfAny(delimiters, start);
				if (end == -1)
					throw new FormatException("Unterminated P2MR descriptor expression.");
				position = end;
				return input.Substring(start, end - start);
			}

			private bool Consume(char value)
			{
				if (position == input.Length || input[position] != value)
					return false;
				position++;
				return true;
			}

			private void Expect(char value)
			{
				if (!Consume(value))
					throw new FormatException($"Expected '{value}' in P2MR descriptor.");
			}
		}
	}
}
#endif
