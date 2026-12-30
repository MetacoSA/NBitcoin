using System;

namespace NBitcoin
{
	public static class ShrincsnetSettings
	{
		public const string Name = "shrincsnet";
		public const string Challenge = "512103ccf12d97810579693a7dc0b44666bd89cb6b04a7f08a01cf10bceb2388d94c9a51ae";
		public const string GenesisHash = "00000008819873e925422c1ff0f99f7cc9bbb232af63a077a480a3633bee1ef6";
		public const int HashstoneActivationHeight = 1;
		public const string ActivationBlockHash = "000001b79fd622b52cdda534e19b38d95414b0aa1ed7fa408e02c6ea7606c6bb";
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
