using NBitcoin.DataEncoders;
using NBitcoin.Protocol;
using System;
using System.Collections.Generic;
using System.Linq;

namespace NBitcoin.Altcoins
{
	// Node source: https://github.com/bitvault-developers/bitvault-node
	public class BitVault : NetworkSetBase
	{
		public static BitVault Instance { get; } = new BitVault();

		public override string CryptoCode => "BVT";

		private BitVault()
		{

		}

#pragma warning disable CS0618 // Type or member is obsolete
		public class BitVaultConsensusFactory : ConsensusFactory
		{
			private BitVaultConsensusFactory()
			{
			}

			public static BitVaultConsensusFactory Instance { get; } = new BitVaultConsensusFactory();

			public override BlockHeader CreateBlockHeader()
			{
				return new BitVaultBlockHeader();
			}

			public override Block CreateBlock()
			{
				return new BitVaultBlock(new BitVaultBlockHeader());
			}

			public override Payload CreatePayload(string command)
			{
				if (command == "headers")
					return new BitVaultHeadersPayload();
				return base.CreatePayload(command);
			}
		}

		/// <summary>
		/// The 80 byte Bitcoin header followed by hashPoH, nPoHIterations and a list of parent block hashes.
		/// The block hash is double SHA256 of the whole header.
		/// </summary>
		public class BitVaultBlockHeader : BlockHeader
		{
			uint256 hashPoH = uint256.Zero;
			uint nPoHIterations;
			List<uint256> hashParentBlocks = new List<uint256>();

			public uint256 HashPoH
			{
				get => hashPoH;
				set => hashPoH = value;
			}

			public uint PoHIterations
			{
				get => nPoHIterations;
				set => nPoHIterations = value;
			}

			public List<uint256> ParentBlockHashes
			{
				get => hashParentBlocks;
				set => hashParentBlocks = value;
			}

			public override void ReadWrite(BitcoinStream stream)
			{
				base.ReadWrite(stream);
				stream.ReadWrite(ref hashPoH);
				stream.ReadWrite(ref nPoHIterations);
				stream.ReadWrite(ref hashParentBlocks);
			}
		}

		/// <summary>
		/// A block ends with the validator signature after the transactions.
		/// </summary>
		public class BitVaultBlock : Block
		{
			byte[] vchBlockSig = new byte[0];

			public BitVaultBlock(BitVaultBlockHeader header) : base(header)
			{
			}

			public byte[] BlockSignature
			{
				get => vchBlockSig;
				set => vchBlockSig = value ?? new byte[0];
			}

			public override void ReadWrite(BitcoinStream stream)
			{
				base.ReadWrite(stream);
				stream.ReadWriteAsVarString(ref vchBlockSig);
			}

			public override ConsensusFactory GetConsensusFactory()
			{
				return BitVaultConsensusFactory.Instance;
			}
		}

		/// <summary>
		/// The node sends each header as a block without transactions: header, a zero transaction count and an empty validator signature.
		/// </summary>
		public class BitVaultHeadersPayload : HeadersPayload
		{
			class BitVaultHeaderWithTxCount : IBitcoinSerializable
			{
				internal BlockHeader Header = new BitVaultBlockHeader();

				public void ReadWrite(BitcoinStream stream)
				{
					using (stream.ConsensusFactoryScope(BitVaultConsensusFactory.Instance))
					{
						stream.ReadWrite(ref Header);
						if (stream.Serializing)
						{
							VarInt.StaticWrite(stream, 0);
							VarInt.StaticWrite(stream, 0);
						}
						else
						{
							VarInt.StaticRead(stream);
							byte[] blockSig = null;
							stream.ReadWriteAsVarString(ref blockSig);
						}
					}
				}
			}

			public override void ReadWriteCore(BitcoinStream stream)
			{
				var headers = stream.Serializing ? Headers.Select(h => new BitVaultHeaderWithTxCount() { Header = h }).ToList() : new List<BitVaultHeaderWithTxCount>();
				stream.ReadWrite(ref headers);
				if (!stream.Serializing)
				{
					Headers.Clear();
					Headers.AddRange(headers.Select(h => h.Header));
				}
			}
		}

#pragma warning restore CS0618 // Type or member is obsolete

		protected override NetworkBuilder CreateMainnet()
		{
			var bech32 = Encoders.Bech32("bv");
			var builder = new NetworkBuilder();
			builder.SetConsensus(new Consensus()
			{
				SubsidyHalvingInterval = 5259600,
				MajorityEnforceBlockUpgrade = 750,
				MajorityRejectBlockOutdated = 950,
				MajorityWindow = 1000,
				BIP34Hash = new uint256("add8ca420f557f62377ec2be6e6f47b96cf2e68160d58aeb7b73433de834cca0"),
				PowLimit = new Target(new uint256("00000fffffffffffffffffffffffffffffffffffffffffffffffffffffffffff")),
				PowTargetTimespan = TimeSpan.FromSeconds(14 * 24 * 60 * 60),
				PowTargetSpacing = TimeSpan.FromSeconds(60),
				PowAllowMinDifficultyBlocks = false,
				PowNoRetargeting = false,
				RuleChangeActivationThreshold = 28224,
				MinerConfirmationWindow = 40320,
				CoinbaseMaturity = 100,
				ConsensusFactory = BitVaultConsensusFactory.Instance,
				SupportSegwit = true
			})
			.SetBase58Bytes(Base58Type.PUBKEY_ADDRESS, new byte[] { 50 })
			.SetBase58Bytes(Base58Type.SCRIPT_ADDRESS, new byte[] { 110 })
			.SetBase58Bytes(Base58Type.SECRET_KEY, new byte[] { 176 })
			.SetBase58Bytes(Base58Type.EXT_PUBLIC_KEY, new byte[] { 0x04, 0x88, 0xB2, 0x1E })
			.SetBase58Bytes(Base58Type.EXT_SECRET_KEY, new byte[] { 0x04, 0x88, 0xAD, 0xE4 })
			.SetBech32(Bech32Type.WITNESS_PUBKEY_ADDRESS, bech32)
			.SetBech32(Bech32Type.WITNESS_SCRIPT_ADDRESS, bech32)
			.SetMagic(0xdbc1c0fb)
			.SetPort(29433)
			.SetRPCPort(14022)
			.SetMaxP2PVersion(70019)
			.SetName("bvt-main")
			.AddAlias("bvt-mainnet")
			.AddAlias("bitvault-mainnet")
			.AddAlias("bitvault-main")
			.SetUriScheme("bitvault")
			.AddDNSSeeds(new[]
			{
				new DNSSeedData("seed.bitvault.club", "seed.bitvault.club"),
				new DNSSeedData("dnsseed.bitvault.club", "dnsseed.bitvault.club"),
			})
			.SetGenesis("010000000000000000000000000000000000000000000000000000000000000000000000eba24915664968d0639069d1f1e53eb1f2a0b90914fd0c3cb11488d6810e020780ebed69ffff0f1edc231400000000000000000000000000000000000000000000000000000000000000000000000000000101000000010000000000000000000000000000000000000000000000000000000000000000ffffffff4d04ffff001d01044555534120546f6461793a2031302f4a616e2f323031342c205461726765743a20446174612073746f6c656e2066726f6d20757020746f203131304d20637573746f6d657273ffffffff0a0000b2d3595bf006160014eda392a8cceed3d01b3e604880b3653482105c9d0000b2d3595bf0061600148770326d3444113f235854211b0c784b2aa887110000b2d3595bf0061600149b3b81217512d267ccba1b0f40b6df43ca2c4fd40000b2d3595bf006160014ab89685343cfdcb43eb328368e449c5f5e4e23040000b2d3595bf0061600148f9139ac544024e3345ffba68ec41d0121f3ea8b0000b2d3595bf0061600146a54bcc47670a983969475f4984dd65feffbce570000b2d3595bf006160014489d7168b21673f8260126b3ebb79f764fe92cf70000b2d3595bf0061600140c056423500add16d449a3dfc7e214ebbe1c6dc90000b2d3595bf006160014298ba818052408b0db1ab584078603e12153c08f0000b2d3595bf0061600140a2040d1c6f3cd552aaf679d56c9e57f3ecab8b10000000000");
			return builder;
		}

		protected override NetworkBuilder CreateTestnet()
		{
			var bech32 = Encoders.Bech32("bvt");
			var builder = new NetworkBuilder();
			builder.SetConsensus(new Consensus()
			{
				SubsidyHalvingInterval = 300,
				MajorityEnforceBlockUpgrade = 51,
				MajorityRejectBlockOutdated = 75,
				MajorityWindow = 100,
				PowLimit = new Target(new uint256("00000fffffffffffffffffffffffffffffffffffffffffffffffffffffffffff")),
				PowTargetTimespan = TimeSpan.FromSeconds(14 * 24 * 60 * 60),
				PowTargetSpacing = TimeSpan.FromSeconds(15),
				PowAllowMinDifficultyBlocks = true,
				PowNoRetargeting = true,
				RuleChangeActivationThreshold = 4032,
				MinerConfirmationWindow = 5760,
				CoinbaseMaturity = 100,
				ConsensusFactory = BitVaultConsensusFactory.Instance,
				SupportSegwit = true
			})
			.SetBase58Bytes(Base58Type.PUBKEY_ADDRESS, new byte[] { 126 })
			.SetBase58Bytes(Base58Type.SCRIPT_ADDRESS, new byte[] { 140 })
			.SetBase58Bytes(Base58Type.SECRET_KEY, new byte[] { 254 })
			.SetBase58Bytes(Base58Type.EXT_PUBLIC_KEY, new byte[] { 0x04, 0x35, 0x87, 0xCF })
			.SetBase58Bytes(Base58Type.EXT_SECRET_KEY, new byte[] { 0x04, 0x35, 0x83, 0x94 })
			.SetBech32(Bech32Type.WITNESS_PUBKEY_ADDRESS, bech32)
			.SetBech32(Bech32Type.WITNESS_SCRIPT_ADDRESS, bech32)
			.SetMagic(0xddbdc8fd)
			.SetPort(12026)
			.SetRPCPort(14023)
			.SetMaxP2PVersion(70019)
			.SetName("bvt-test")
			.AddAlias("bvt-testnet")
			.AddAlias("bitvault-test")
			.AddAlias("bitvault-testnet")
			.SetUriScheme("bitvault")
			.SetGenesis("010000000000000000000000000000000000000000000000000000000000000000000000ad0f7d7518fc1e90ed28bd0e444ccd8e24d94688355705ed2142006b49d9dd72d2a86a5af0ff0f1ed1cb2400000000000000000000000000000000000000000000000000000000000000000000000000000101000000010000000000000000000000000000000000000000000000000000000000000000ffffffff4d04ffff001d01044555534120546f6461793a2031302f4a616e2f323031342c205461726765743a20446174612073746f6c656e2066726f6d20757020746f203131304d20637573746f6d657273ffffffff01401f0000000000000200ac0000000000");
			return builder;
		}

		protected override NetworkBuilder CreateRegtest()
		{
			var bech32 = Encoders.Bech32("bvrt");
			var builder = new NetworkBuilder();
			builder.SetConsensus(new Consensus()
			{
				SubsidyHalvingInterval = 21024000,
				MajorityEnforceBlockUpgrade = 750,
				MajorityRejectBlockOutdated = 950,
				MajorityWindow = 1000,
				PowLimit = new Target(new uint256("7fffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff")),
				PowTargetTimespan = TimeSpan.FromSeconds(14 * 24 * 60 * 60),
				PowTargetSpacing = TimeSpan.FromSeconds(1),
				PowAllowMinDifficultyBlocks = true,
				PowNoRetargeting = true,
				RuleChangeActivationThreshold = 108,
				MinerConfirmationWindow = 144,
				CoinbaseMaturity = 100,
				ConsensusFactory = BitVaultConsensusFactory.Instance,
				SupportSegwit = true
			})
			.SetBase58Bytes(Base58Type.PUBKEY_ADDRESS, new byte[] { 111 })
			.SetBase58Bytes(Base58Type.SCRIPT_ADDRESS, new byte[] { 196 })
			.SetBase58Bytes(Base58Type.SECRET_KEY, new byte[] { 239 })
			.SetBase58Bytes(Base58Type.EXT_PUBLIC_KEY, new byte[] { 0x04, 0x35, 0x87, 0xCF })
			.SetBase58Bytes(Base58Type.EXT_SECRET_KEY, new byte[] { 0x04, 0x35, 0x83, 0x94 })
			.SetBech32(Bech32Type.WITNESS_PUBKEY_ADDRESS, bech32)
			.SetBech32(Bech32Type.WITNESS_SCRIPT_ADDRESS, bech32)
			.SetMagic(0xdbc1c0fb)
			.SetPort(29433)
			.SetRPCPort(18443)
			.SetMaxP2PVersion(70019)
			.SetName("bvt-reg")
			.AddAlias("bvt-regtest")
			.AddAlias("bitvault-reg")
			.AddAlias("bitvault-regtest")
			.SetUriScheme("bitvault")
			.SetGenesis("0100000000000000000000000000000000000000000000000000000000000000000000009f63f8639eb9730d896f25c993364446b79561cf5800b0b3077722f44910f8513a22915affff7f2004000000000000000000000000000000000000000000000000000000000000000000000000000000000101000000010000000000000000000000000000000000000000000000000000000000000000ffffffff4d04ffff001d01044555534120546f6461793a2031302f4a616e2f323031342c205461726765743a20446174612073746f6c656e2066726f6d20757020746f203131304d20637573746f6d657273ffffffff010000f444829163450200ac0000000000");
			return builder;
		}
	}
}
