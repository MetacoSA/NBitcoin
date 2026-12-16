#nullable enable
#if HAS_SPAN
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NBitcoin.Crypto;
using NBitcoin.DataEncoders;
using NBitcoin.WalletPolicies;
using Newtonsoft.Json.Linq;
using Xunit;

namespace NBitcoin.Tests
{
	public class P2MRTests
	{
		[Theory]
		[Trait("UnitTest", "UnitTest")]
		[InlineData("p2mr_construction.json", 7, 2)]
		[InlineData("p2mr_pqc_construction.json", 6, 1)]
		public void MatchesBip360ConstructionVectors(string fixture, int valid, int invalid)
		{
			var path = Path.Combine(AppContext.BaseDirectory, "data", "p2mr", fixture);
			var vectors = (JArray)JObject.Parse(File.ReadAllText(path))["test_vectors"]!;
			var accepted = 0;
			var rejected = 0;
			foreach (var vector in vectors)
			{
				var expected = vector["expected"]!;
				var leaves = new List<TapScript>();
				if (expected["error"] is not null)
				{
					Assert.Throws<FormatException>(() => ParseTree(vector["given"]!["scriptTree"]!, leaves));
					rejected++;
					continue;
				}

				var tree = ParseTree(vector["given"]!["scriptTree"]!, leaves);
				var intermediary = vector["intermediary"]!;
				Assert.Equal(intermediary["merkleRoot"]!.Value<string>(), Hex(tree.MerkleRoot.ToBytes()));
				Assert.Equal(intermediary["leafHashes"]!.Values<string>(), leaves.Select(leaf => Hex(leaf.LeafHash.ToBytes())));
				Assert.Equal(expected["scriptPubKey"]!.Value<string>(), tree.ScriptPubKey.ToHex());
				string address = expected["bip350Address"]!.Value<string>()!;
				Assert.Equal(address, tree.GetAddress(Network.Main).ToString());
				Assert.Equal(tree.MerkleRoot, BitcoinP2MRAddress.Create(address, Network.Main).MerkleRoot);
				var controls = expected["scriptPathControlBlocks"]!.Values<string>().ToArray();
				Assert.Equal(leaves.Count, controls.Length);
				for (int i = 0; i < leaves.Count; i++)
				{
					var leaf = leaves[i];
					var proof = P2MRControlBlock.Parse(Encoders.Hex.DecodeData(controls[i]!));
					Assert.Contains(proof, tree.GetControlBlocks(leaf));
					Assert.True(proof.VerifyCommitment(leaf, tree.MerkleRoot));
				}
				accepted++;
			}
			Assert.Equal(valid, accepted);
			Assert.Equal(invalid, rejected);
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void AddressRecognitionIsExplicitOutsideHashcoverNetworks()
		{
			var tree = P2MRSpendInfo.FromLeaf(new TapScript(new Script(OpcodeType.OP_1), TapLeafVersion.C0));
			var main = tree.GetAddress(Network.Main);
			Assert.Equal(main, BitcoinP2MRAddress.Create(main.ToString().ToUpperInvariant(), Network.Main));
			Assert.Throws<FormatException>(() => BitcoinP2MRAddress.Create(main.ToString(), Network.RegTest));
			Assert.Throws<FormatException>(() => BitcoinAddress.Create(main.ToString(), Network.Main));
			Assert.Throws<FormatException>(() => BitcoinP2MRAddress.Create("bC" + main.ToString().Substring(2), Network.Main));
			Assert.Null(tree.ScriptPubKey.GetDestinationAddress(Network.Main));
			Assert.True(tree.ScriptPubKey.IsScriptType(ScriptType.P2MR));
			Assert.Equal(main, BitcoinP2MRAddress.FromScriptPubKey(tree.ScriptPubKey, Network.Main));
			Assert.Null(BitcoinP2MRAddress.FromScriptPubKey(Script.FromHex("524c20" + Hex(tree.MerkleRoot.ToBytes())), Network.Main));

			var shrincsnet = Bitcoin.Instance.Shrincsnet;
			BitcoinAddress b32 = main;
			var addr = Assert.IsType<BitcoinP2MRAddress>(b32.ToNetwork(shrincsnet));
			Assert.Equal(addr, BitcoinAddress.Create(addr.ToString(), shrincsnet));
			Assert.Equal(addr, tree.ScriptPubKey.GetDestinationAddress(shrincsnet));

			var encoder = Encoders.Bech32("bc");
			var data = encoder.DecodeDataRaw(main.ToString(), out _);
			var wrongChecksum = encoder.EncodeData(data, Bech32EncodingType.BECH32);
			Assert.Throws<FormatException>(() => BitcoinP2MRAddress.Create(wrongChecksum, Network.Main));
			Assert.Throws<FormatException>(() => BitcoinP2MRAddress.Create(encoder.Encode(2, new byte[31]), Network.Main));
			Assert.Throws<FormatException>(() => BitcoinP2MRAddress.Create(encoder.Encode(3, new byte[32]), Network.Main));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void CustomNetworkCanChooseP2MRHrp()
		{
			const string name = "P2MRTestNetwork";
			var builder = new NetworkBuilder();
			builder.CopyFrom(Network.RegTest);
			var network = builder.SetName(name).SetChainName(new ChainName(name)).SetMagic(0x16011a30)
				.SetBech32(Bech32Type.P2MR_ADDRESS, "p2mrunittest").BuildAndRegister();
			var output = new BitcoinP2MRAddress(uint256.One, network);
			Assert.StartsWith("p2mrunittest1z", output.ToString(), StringComparison.Ordinal);
			Assert.Equal(output, BitcoinAddress.Create(output.ToString(), network));
			Assert.Equal(output, output.ScriptPubKey.GetDestinationAddress(network));
			Assert.Throws<FormatException>(() => BitcoinP2MRAddress.Create(Encoders.Bech32("bcrt").Encode(2, uint256.One.ToBytes()), network));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void MaxDepthAndPreservedPathOrdering()
		{
			var leaf = new TapScript(new Script(OpcodeType.OP_1), TapLeafVersion.C0);
			var tree = P2MRSpendInfo.FromLeaf(leaf);
			var branch = Enumerable.Range(1, P2MRControlBlock.MaxDepth).Select(i => new uint256((ulong)i)).ToArray();
			foreach (var hash in branch)
				tree = P2MRSpendInfo.Combine(tree, P2MRSpendInfo.FromHiddenNode(hash));

			var control = tree.GetControlBlock(leaf);
			Assert.Equal(branch, control.MerklePath);
			Assert.Equal(4097, control.ToBytes().Length);
			Assert.Equal(control, P2MRControlBlock.Parse(control.ToBytes()));
			Assert.True(control.VerifyCommitment(leaf, tree.MerkleRoot));
			Assert.False(control.VerifyCommitment(new TapScript(leaf.Script, (TapLeafVersion)0xfa), tree.MerkleRoot));
			Assert.False(P2MRControlBlock.TryParse(new byte[0], out _));
			Assert.False(P2MRControlBlock.TryParse(new byte[] { 0xc1, 0x00 }, out _));
			Assert.False(P2MRControlBlock.TryParse(new byte[] { 0xc0 }, out _));
			Assert.False(P2MRControlBlock.TryParse(new byte[] { 0xc1 }.Concat(new byte[129 * 32]).ToArray(), out _));
			Assert.Throws<ArgumentException>(() => P2MRSpendInfo.Combine(tree, P2MRSpendInfo.FromHiddenNode(uint256.Zero)));
			Assert.Throws<ArgumentException>(() => P2MRSpendInfo.FromLeaf(new TapScript(leaf.Script, (TapLeafVersion)0xc1)));
			Assert.Throws<ArgumentException>(() => P2MRSpendInfo.FromHiddenNode(tree.MerkleRoot).GetControlBlock(leaf));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void WitnessUsesArgumentScriptProofAnnexOrdering()
		{
			var leaf = new TapScript(new Script(OpcodeType.OP_DROP, OpcodeType.OP_1), TapLeafVersion.C0);
			var control = P2MRSpendInfo.FromLeaf(leaf).GetControlBlock(leaf);
			var argument = new byte[] { 0x04, 0x50 };
			var annex = new byte[] { 0x50, 0x02 };
			var wit = control.CreateWitness(leaf, new[] { argument }, annex);
			Assert.Equal(4, wit.PushCount);
			Assert.Equal(argument, wit[0]);
			Assert.Equal(leaf.Script.ToBytes(), wit[1]);
			Assert.Equal(new byte[] { 0xc1 }, wit[2]);
			Assert.Equal(annex, wit[3]);
			Assert.Throws<ArgumentException>(() => control.CreateWitness(leaf, Array.Empty<byte[]>(), new byte[] { 0x01 }));
			Assert.Throws<ArgumentException>(() => control.CreateWitness(new TapScript(leaf.Script, (TapLeafVersion)0xfa), Array.Empty<byte[]>()));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void RepeatedIdenticalSubtreesHaveOneProof()
		{
			var leaf = new TapScript(new Script(OpcodeType.OP_1), TapLeafVersion.C0);
			var tree = P2MRSpendInfo.FromLeaf(leaf);
			for (int i = 0; i < P2MRControlBlock.MaxDepth; i++)
				tree = P2MRSpendInfo.Combine(tree, tree);
			var proof = Assert.Single(tree.GetControlBlocks(leaf));
			Assert.True(proof.VerifyCommitment(leaf, tree.MerkleRoot));
			Assert.Equal(P2MRControlBlock.MaxDepth, proof.MerklePath.Count);
			Assert.Equal(proof, tree.GetControlBlock(leaf));
			Assert.Empty(tree.GetControlBlocks(new TapScript(new Script(OpcodeType.OP_0), TapLeafVersion.C0)));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void TaggedDescriptorRebuildsHdAddressesAndProofs()
		{
			using var secret = ShrincsPrivateKey.FromSeed(new byte[48], depth: 1);
			var branch = ExtKey.CreateFromSeed(new byte[32]).Neuter().Derive(1);
			var shrincsnet = Bitcoin.Instance.Shrincsnet;
			var descriptor = HashcoverDescriptor.CreateTaggedWallet(branch, secret.PubKey, shrincsnet);
			var restored = HashcoverDescriptor.Parse(descriptor.ToString(), shrincsnet);
			Assert.True(restored.IsRanged);
			Assert.Equal(descriptor.ToString(), restored.ToString());
			foreach (int index in new[] { 0, 10, int.MaxValue })
			{
				var child = branch.Derive((uint)index);
				var schnorr = new TapScript(new Script(Op.GetPushOp(child.PubKey.TaprootInternalKey.ToBytes()), OpcodeType.OP_CHECKSIG), TapLeafVersion.C0);
				var pq = new TapScript(new Script(Op.GetPushOp(Hashes.SHA256(child.ChainCode)), OpcodeType.OP_DROP,
					Op.GetPushOp(secret.PubKey.ToBytes()), OpcodeType.OP_CHECKSHRINCS), TapLeafVersion.C0);
				var expected = P2MRSpendInfo.Combine(P2MRSpendInfo.FromLeaf(schnorr), P2MRSpendInfo.FromLeaf(pq));
				var derived = restored.Derive(index);
				Assert.Equal(expected.GetAddress(shrincsnet), derived.GetAddress(shrincsnet));
				Assert.Equal(expected.GetControlBlock(schnorr), derived.GetControlBlock(schnorr));
				Assert.Equal(expected.GetControlBlock(pq), derived.GetControlBlock(pq));
			}
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void DescriptorSupportsHiddenNodesRawLeavesAndRejectsBadGrammar()
		{
			string root = Hex(uint256.One.ToBytes());
			string raw = $"p2mr({{raw(51,fa),hidden({root})}})";
			var expression = Miniscript.AddChecksum(raw);
			var tree = HashcoverDescriptor.Parse(expression, Network.RegTest);
			var leaf = new TapScript(new Script(OpcodeType.OP_1), (TapLeafVersion)0xfa);
			Assert.False(tree.IsRanged);
			Assert.Equal(uint256.One, Assert.Single(tree.Derive().GetControlBlock(leaf).MerklePath));
			Assert.Throws<FormatException>(() => HashcoverDescriptor.Parse(raw, Network.RegTest));
			Assert.Throws<FormatException>(() => HashcoverDescriptor.Parse(expression + "u", Network.RegTest));
			Assert.Throws<FormatException>(() => HashcoverDescriptor.Parse(Miniscript.AddChecksum("mr(raw(51,c1))"), Network.RegTest));
			Assert.Throws<FormatException>(() => HashcoverDescriptor.Parse(Miniscript.AddChecksum("mr({raw(51)})"), Network.RegTest));
			var xpub = ExtKey.CreateFromSeed(new byte[32]).Neuter().GetWif(Network.RegTest);
			Assert.Throws<FormatException>(() => HashcoverDescriptor.Parse(Miniscript.AddChecksum($"mr(pk({xpub}/0'))"), Network.RegTest));
			string tooDeep = "raw(51)";
			for (int depth = 0; depth <= P2MRControlBlock.MaxDepth; depth++)
				tooDeep = $"{{raw(51),{tooDeep}}}";
			Assert.Throws<FormatException>(() => HashcoverDescriptor.Parse(Miniscript.AddChecksum($"mr({tooDeep})"), Network.RegTest));
		}

		[Fact]
		[Trait("UnitTest", "UnitTest")]
		public void DescriptorSupportsFixedKeysAndExtendedKeyOrigins()
		{
			using var secret = ShrincsPrivateKey.FromSeed(new byte[48], depth: 1);
			var master = ExtKey.CreateFromSeed(new byte[32]);
			var branch = master.Neuter().Derive(1);
			var child = branch.Derive(10);
			string pk = Hex(child.PubKey.TaprootInternalKey.ToBytes());
			string pq = Hex(secret.PubKey.ToBytes());
			var fixedTree = HashcoverDescriptor.Parse($"mr({{pk({pk}),shrincs({pq})}})", Network.RegTest, requireChecksum: false);
			string rangedKey = $"[{master.PrivateKey.PubKey.GetHDFingerPrint()}]{master.Neuter().GetWif(Network.RegTest)}/1/*";
			var rangedTree = HashcoverDescriptor.Parse($"mr({{pk({rangedKey}),shrincs({pq})}})", Network.RegTest, requireChecksum: false);
			Assert.False(fixedTree.IsRanged);
			Assert.True(rangedTree.IsRanged);
			Assert.Equal(fixedTree.Derive().MerkleRoot, rangedTree.Derive(10).MerkleRoot);
			Assert.NotEqual(fixedTree.Derive().MerkleRoot, rangedTree.Derive(11).MerkleRoot);
			Assert.Throws<ArgumentOutOfRangeException>(() => rangedTree.Derive(-1));
		}

		private static P2MRSpendInfo ParseTree(JToken node, List<TapScript> leaves)
		{
			if (node is JArray { Count: 2 } branch)
				return P2MRSpendInfo.Combine(ParseTree(branch[0], leaves), ParseTree(branch[1], leaves));
			if (node is not JObject leaf)
				throw new FormatException("P2MR requires a script tree.");
			var tap = new TapScript(Script.FromHex(leaf["script"]!.Value<string>()!), (TapLeafVersion)leaf["leafVersion"]!.Value<byte>());
			leaves.Add(tap);
			return P2MRSpendInfo.FromLeaf(tap);
		}

		private static string Hex(byte[] input) => Encoders.Hex.EncodeData(input);
	}
}
#endif
