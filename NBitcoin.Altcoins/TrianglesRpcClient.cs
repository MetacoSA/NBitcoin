using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using NBitcoin.RPC;
using NBitcoin.DataEncoders;

namespace NBitcoin.Altcoins
{
    /// <summary>Read-only classic TRI RPC adapter. No implicit Bitcoin decimal conversion.</summary>
    public sealed class TrianglesRpcClient
    {
        private readonly RPCClient rpc;
        public TrianglesRpcClient(RPCClient rpc)
        {
            this.rpc = rpc ?? throw new ArgumentNullException(nameof(rpc));
            if (rpc.Network.NetworkSet != TrianglesNetwork.Instance)
                throw new ArgumentException("TRI network required.", nameof(rpc));
        }

        public async Task<int> GetBlockCountAsync(CancellationToken cancellationToken = default)
        {
            var response = await rpc.SendCommandAsync("getblockcount", cancellationToken).ConfigureAwait(false);
            return int.Parse(response.Result.ToString(), CultureInfo.InvariantCulture);
        }

        public async Task<TrianglesTransaction> GetRawTransactionAsync(uint256 txid, CancellationToken cancellationToken = default)
        {
            if (txid == null) throw new ArgumentNullException(nameof(txid));
            var response = await rpc.SendCommandAsync("getrawtransaction", cancellationToken, txid.ToString(), 0).ConfigureAwait(false);
            var transaction = TrianglesTransaction.Parse(response.Result.ToString());
            if (transaction.GetHash() != txid)
                throw new FormatException("RPC transaction ID does not match raw bytes.");
            return transaction;
        }

        public async Task<TrianglesBlock> GetBlockAsync(uint256 hash, CancellationToken cancellationToken = default)
        {
            if (hash == null) throw new ArgumentNullException(nameof(hash));
            var response = await rpc.SendCommandAsync("getblock", cancellationToken, hash.ToString(), 0).ConfigureAwait(false);
            string hex = response.Result.ToString();
            var bytes = Encoders.Hex.DecodeData(hex);
            var block = (TrianglesBlock)Block.Load(bytes, TrianglesConsensusFactory.Instance);
            if (block.GetHash() != hash || !block.CheckMerkleRoot() || !string.Equals(Encoders.Hex.EncodeData(block.ToBytes()), hex, StringComparison.OrdinalIgnoreCase))
                throw new FormatException("RPC block data does not match requested hash, merkle root or canonical bytes.");
            return block;
        }
    }
}
