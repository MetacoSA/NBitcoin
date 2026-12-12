using NBitcoin.Crypto;
using System;
using System.IO;
using System.Linq;

namespace NBitcoin
{
	public record struct SignetSettings(string Name, string Challenge, string GenesisBlock, string[] NetworkSeeds)
	{
		public const string DEFAULT_SIGNET_NAME = "signet";

		public const string DEFAULT_SIGNET_CHALLENGE =
			"512103ad5e0edad18cb1f0fc0d28a3d4f1f3e445640337489abb10404f2d1e086be430210359ef5021964fe22d6f8e05b2463c9540ce96883fe3b278760f048f5189f2e6c452ae";

		public const string DEFAULT_SIGNET_GENESIS_BLOCK =			"0100000000000000000000000000000000000000000000000000000000000000000000003ba3edfd7a7b12b27ac72c3e67768f617fc81bc3888a51323a9fb8aa4b1e5e4a008f4d5fae77031e8ad222030101000000010000000000000000000000000000000000000000000000000000000000000000ffffffff4d04ffff001d0104455468652054696d65732030332f4a616e2f32303039204368616e63656c6c6f72206f6e206272696e6b206f66207365636f6e64206261696c6f757420666f722062616e6b73ffffffff0100f2052a01000000434104678afdb0fe5548271967f1a67130b7105cd6a828e03909a67962e0ea1f61deb649f6bc3f4cef38c4f35504e51ec112de5c384df7ba0b8d578a4c702b6bf11d5fac00000000";

		public static readonly string[] DEFAULT_SIGNET_NETWORK_SEEDS = new[]
		{
			"178.128.221.177",
			"2a01:7c8:d005:390::5"
		};

		public static readonly SignetSettings Default =
			new(DEFAULT_SIGNET_NAME, DEFAULT_SIGNET_CHALLENGE, DEFAULT_SIGNET_GENESIS_BLOCK, DEFAULT_SIGNET_NETWORK_SEEDS);
	}

	public partial class Bitcoin
	{
		static readonly ChainName SignetName = new ChainName(SignetSettings.DEFAULT_SIGNET_NAME);

		public Network Signet => _Networks[SignetName];

		private Network CreateSignet(
			string name = SignetSettings.DEFAULT_SIGNET_NAME,
			string challenge = SignetSettings.DEFAULT_SIGNET_CHALLENGE,
			string genesisBlock = SignetSettings.DEFAULT_SIGNET_GENESIS_BLOCK,
			string[] networkSeeds = null,
			TimeSpan? targetSpacing = null,
			DNSSeedData[] dnsSeeds = null,
			bool registerDefaultCookiePath = true)
		{
			networkSeeds ??= SignetSettings.DEFAULT_SIGNET_NETWORK_SEEDS;
			NetworkBuilder builder = new NetworkBuilder();
			builder.SetChainName(name == SignetSettings.DEFAULT_SIGNET_NAME ? SignetName : new ChainName(name));
			builder.SetNetworkSet(this);
			builder.SetConsensus(new Consensus()
				{
					SubsidyHalvingInterval = 210000,
					MajorityEnforceBlockUpgrade = 750,
					MajorityRejectBlockOutdated = 950,
					MajorityWindow = 1000,
					BIP34Hash = new uint256(),
					PowLimit = new Target(
						new uint256("00000377ae000000000000000000000000000000000000000000000000000000")),
					PowTargetTimespan = TimeSpan.FromSeconds(14 * 24 * 60 * 60),
					PowTargetSpacing = targetSpacing ?? TimeSpan.FromSeconds(10 * 60),
					PowAllowMinDifficultyBlocks = false,
					PowNoRetargeting = false,
					RuleChangeActivationThreshold = 1916,
					MinerConfirmationWindow = 2016,
					CoinbaseMaturity = 100,
					SupportSegwit = true,
					SupportTaproot = true
				})
				.SetBase58Bytes(Base58Type.PUBKEY_ADDRESS, new byte[] {111})
				.SetBase58Bytes(Base58Type.SCRIPT_ADDRESS, new byte[] {196})
				.SetBase58Bytes(Base58Type.SECRET_KEY, new byte[] {239})
				.SetBase58Bytes(Base58Type.EXT_PUBLIC_KEY, new byte[] {0x04, 0x35, 0x87, 0xCF})
				.SetBase58Bytes(Base58Type.EXT_SECRET_KEY, new byte[] {0x04, 0x35, 0x83, 0x94})
				.SetBech32(Bech32Type.WITNESS_PUBKEY_ADDRESS, "tb")
				.SetBech32(Bech32Type.WITNESS_SCRIPT_ADDRESS, "tb")
				.SetBech32(Bech32Type.TAPROOT_ADDRESS, "tb")
				.SetMagic(GetSignetMagic(challenge))
				.SetPort(38333)
				.SetRPCPort(38332)
				.SetName(name)
				.SetGenesis(genesisBlock);

			if (name == SignetSettings.DEFAULT_SIGNET_NAME)
			{
				builder.AddAlias("bitcoin-signet");
				builder.AddAlias("btc-signet");
				builder.AddDNSSeeds(new[]
				{
					new DNSSeedData("bitcoin.sprovoost.nl", "seed.signet.bitcoin.sprovoost.nl"),
					new DNSSeedData("achownodes.xyz", "seed.signet.achownodes.xyz")
				});
			}

			if (dnsSeeds != null)
				builder.AddDNSSeeds(dnsSeeds);

			if (networkSeeds != null)
			{
				builder.AddSeeds(networkSeeds.Select(o => new Protocol.NetworkAddress(System.Net.IPAddress.Parse(o))));
			}
			else if (name == SignetSettings.DEFAULT_SIGNET_NAME)
			{
				builder.AddSeeds(SignetSettings.DEFAULT_SIGNET_NETWORK_SEEDS.Select(o => new Protocol.NetworkAddress(System.Net.IPAddress.Parse(o))));
			}

			var network = builder.BuildAndRegister();

			var data = registerDefaultCookiePath ? Network.GetDefaultDataFolder("bitcoin") : null;
			if (data != null)
			{
				var signetCookie = Path.Combine(data, name, ".cookie");
				RPC.RPCClient.RegisterDefaultCookiePath(network, signetCookie);
			}

			_Networks.TryAdd(SignetName, network);
			return network;
		}

		private static uint GetSignetMagic(string challengeHex)
		{
			var challengeBytes = DataEncoders.Encoders.Hex.DecodeData(challengeHex);
			var challenge = new Script(challengeBytes);
			MemoryStream ms = new MemoryStream();
			BitcoinStream bitcoinStream = new BitcoinStream(ms, true);
			bitcoinStream.ReadWrite(challenge);
			var h = Hashes.DoubleSHA256RawBytes(ms.ToArray(), 0, (int) ms.Length);
			return Utils.ToUInt32(h, true);
		}

		public Network InitCustomSignet(SignetSettings? settings = null)
		{
			var s = settings ?? SignetSettings.Default;
			if (string.Equals(s.Name, ShrincsnetSettings.Name, StringComparison.OrdinalIgnoreCase))
				throw new ArgumentException("Use Bitcoin.Instance.Shrincsnet for this reserved network name.", nameof(settings));

			if (_Networks.TryGetValue(new ChainName(string.IsNullOrWhiteSpace(s.Name) ? SignetSettings.DEFAULT_SIGNET_NAME : s.Name), out var network))
				return network;

			var customSignet = CreateSignet(s.Name, s.Challenge, s.GenesisBlock, s.NetworkSeeds);
			_Networks.TryAdd(customSignet.ChainName, customSignet);
			return customSignet;
		}
	}
}
