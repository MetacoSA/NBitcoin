# Hashcover and P2MR

NBitcoin implements the experimental [Pay-to-Merkle-Root draft](https://github.com/bitcoin-hashcover/bips/blob/a38ff544a5ccfe96fea45fcbaf6b53d0b0e5ddbd/bip-0360.mediawiki) and [CHECKSHRINCS draft](https://github.com/bitcoin-hashcover/bips/blob/a38ff544a5ccfe96fea45fcbaf6b53d0b0e5ddbd/bip-checkshrincs.md) on .NET 10 and .NET Standard 2.1. P2MR is a native witness version 2 output whose 32-byte program commits to a script tree. Each spend reveals the script and its Merkle proof. Version `0xc0` leaves execute tapscript at depths 0 through 128. CHECKSHRINCS, CHECKSHRINCSVERIFY, and CHECKSHRINCSADD also work in Taproot script paths when enabled. [Hashstone](hashstone.md) extends the same script environment with 66-byte P-521 keys in `OP_CHECKSIG*`.

## Build and verify a spend

The following example creates an output and signs a synthetic input using stateless SHRINCS on SHRINCSnet. Use valueless test coins and keep the example's addresses unfunded.

```csharp
using System;
using NBitcoin;
using NBitcoin.Crypto;

var network = Bitcoin.Instance.Shrincsnet;
using var key = ShrincsPrivateKey.Generate(depth: 1);
using var paymentKey = new Key();
var leaf = new TapScript(new Script(
    Op.GetPushOp(key.PubKey.ToBytes()), OpcodeType.OP_CHECKSHRINCS), TapLeafVersion.C0);
var tree = P2MRSpendInfo.FromLeaf(leaf);
BitcoinP2MRAddress address = tree.GetAddress(network);
var path = HashcoverSpendPath.FromP2MR(leaf, tree.GetControlBlock(leaf));
var funding = new Coin(new OutPoint(uint256.One, 0), new TxOut(Money.Satoshis(100_000), tree.ScriptPubKey));
var transaction = network.CreateTransactionBuilder()
    .AddHashcoverSpend(funding, path, key, scriptVerify: ScriptVerify.ShrincsnetHashcover)
    .Send(paymentKey.PubKey.WitHash.GetAddress(network), Money.Satoshis(60_000))
    .SetChange(address)
    .SendEstimatedFees(new FeeRate(2m))
    .BuildTransaction(sign: true);

var validator = transaction.CreateValidator(new[] { funding.TxOut });
validator.ScriptVerify = ScriptVerify.ShrincsnetHashcover;
if (!validator.TryValidateInput(0, out var result))
    throw new InvalidOperationException(result.Error.ToString());
Console.WriteLine(address);
Console.WriteLine(transaction.GetVirtualSize());
```

Combine trees with `P2MRSpendInfo.Combine` and represent concealed subtrees with `FromHiddenNode`. For a repeated script, `GetControlBlock` selects the shortest proof and `GetControlBlocks` enumerates distinct proofs. Use `BitcoinP2MRAddress.Create` for explicitly parsing witness v2 Bech32m strings. Generic address parsing recognizes them on SHRINCSnet or networks whose builder explicitly sets a P2MR encoder.

Use `ShrincsTransactionSignature` to sign directly with any of the seven Taproot sighash values, and pass the annex hash and executed code-separator position through `TaprootExecutionData` when needed. For builder integration and shared signing, see [Hashcover transactions and PSBTs](hashcover-psbt.md).

## Select a script verification profile

The network profile configures signet parameters and address encoding. Pick script verification flags separately, based on the rules enforced by your connected node. The [SHRINCSnet activation block](https://mempool.shrincsnet.com/api/block-height/1850) identifies the test chain in addition to its shared signet genesis and address prefix.

| Profile | Scope |
| --- | --- |
| `ScriptVerify.Hashcover` | Standard verification with the reference Hashcover P2MR and CHECKSHRINCS rules. |
| `ScriptVerify.Hashstone` | Hashcover plus the P-521 packed66 keys in tapscript `OP_CHECKSIG*`. |
| `ScriptVerify.ShrincsnetHashcover` | Standard verification with SHRINCSnet's rules for large tapscript stack elements. Add `P521` for the P-521 keys it enforces from [block 6990](hashstone.md#shrincsnet). |
| `Consensus` with `P2MR` and `CheckShrincs` | Script checks with the Hashcover reference rules and without the standard policy flags. Add `RestrictLargeTapscriptElements` for the SHRINCSnet variant. |

Bitcoin's standard verification defaults continue to use its existing rules. These Hashcover profiles cover the proposed opcodes and `0xc0` leaves. Use a compatible node to validate chain history, activation, UTXOs, and broadcast admission.

Script verification and relay policy are separate. `HashcoverWitnessPolicy.IsStandard` checks witness relay limits. It accepts items up to 80 bytes under the reference Hashcover policy, up to 133 bytes for a P-521 key when `P521` is active, and up to 5,778 bytes on SHRINCSnet when the leaf script contains a CHECKSHRINCS opcode. `Hashstone` accepts 5,778 bytes for CHECKSHRINCS scripts as well. Relay treats annexes as nonstandard. Other transaction and mempool rules still apply. [Reference node policy](https://github.com/bitcoin-hashcover/bitcoin/blob/f546324fd461e0794273c7cbe0f2c5e1cf1195ce/src/policy/policy.cpp) · [SHRINCSnet node policy](https://github.com/shrincsnet/bitcoin-dev/blob/a4e4dbfd6bbec632e352b2138fce2a2b0635bffc/src/policy/policy.cpp)

## Export a watch-only policy

`HashcoverDescriptor` is an experimental watch-only format. It accepts `mr(tree)` or `p2mr(tree)` with a binary tree written as `{left,right}` and the existing descriptor checksum. Leaves may be `raw(scriptHex[,versionHex])`, `hidden(rootHex)`, `pk(key)`, `p521(publicKeyHex)`, `shrincs(publicKeyHex)`, or `tagged_shrincs(extendedPublicKey,publicKeyHex)`. A Schnorr key may be x-only, compressed, or an extended public key. An extended public key may include an unhardened path and a final `/*` wildcard. Keep watch-only exports private because their holders can derive the same addresses.

For the Canopy policy, `HashcoverDescriptor.CreateTaggedWallet(branchXpub, branchShrincsKey, network)` creates a ranged descriptor with two leaves. Call `ToString()` to export it, then use `HashcoverDescriptor.Parse(descriptor, network).Derive(index)` to reconstruct the tree and address. The tag is the SHA-256 hash of the child BIP32 chain code. It gives each address a distinct SHRINCS leaf commitment even when the branch shares one SHRINCS key. Either leaf can spend the output. A party that compromises the Schnorr key and can reconstruct its proof can spend through that leaf.

See the [construction vectors](../../NBitcoin.Tests/data/p2mr/README.md), the [SHRINCS guide](shrincs.md), and the [offline wallet examples](../examples/ShrincsWallet/).
