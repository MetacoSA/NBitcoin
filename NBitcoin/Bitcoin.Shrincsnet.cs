using System;

namespace NBitcoin
{
	public static class ShrincsnetSettings
	{
		public const string Name = "shrincsnet";
		public const string Challenge = "512103e315631984f5d5cbe7e95fe0cf05e9807e90a951c63fa4c01935e59286fb612551ae";
		public const string GenesisHash = "00000008819873e925422c1ff0f99f7cc9bbb232af63a077a480a3633bee1ef6";
		public const int HashcoverActivationHeight = 1850;
		public const string ActivationBlockHash = "0000017290092a4e4828d1831cbe749c56fb938e8c1fb87e784825f31a91bf3f";
		public const string PeerHost = "shrincsnet.com";
	}

	public partial class Bitcoin
	{
		private static readonly Lazy<Network> ShrincsnetNetwork = new(() => Instance.CreateShrincsnet());

		/// <summary>Registers and returns the custom SHRINCSnet test signet.</summary>
		/// <remarks>Wallets must validate the chain checkpoint and use a node that enforces the network's draft rules.</remarks>
		public Network Shrincsnet => ShrincsnetNetwork.Value;

		private Network CreateShrincsnet()
		{
			var network = CreateSignet(name: ShrincsnetSettings.Name, challenge: ShrincsnetSettings.Challenge,
				networkSeeds: Array.Empty<string>(), targetSpacing: TimeSpan.FromSeconds(150),
				dnsSeeds: new[] { new DNSSeedData(ShrincsnetSettings.PeerHost, ShrincsnetSettings.PeerHost) },
				registerDefaultCookiePath: false);
			_Networks.TryAdd(network.ChainName, network);
			return network;
		}
	}
}
