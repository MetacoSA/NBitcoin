# Hashstone and P-521

[Hashstone](https://hashstone.org/) adds a non-secp256k1 elliptic curve to Hashcover. A 66-byte public key in BIP 342 tapscript becomes a P-521 packed66 Schnorr key for `OP_CHECKSIG`, `OP_CHECKSIGVERIFY`, and `OP_CHECKSIGADD`. Existing 32-byte secp256k1 keys, 48-byte SHRINCS keys, leaf versions, and opcodes keep their current rules. The library implements the draft at [bip-p521-tapscript `e763b36e`](https://github.com/rbitcoin-org/bips/blob/e763b36efe1c661eb56c678a6bf3048065a2375f/bip-p521-tapscript.md), [bip-p521-schnorr `e763b36e`](https://github.com/rbitcoin-org/bips/blob/e763b36efe1c661eb56c678a6bf3048065a2375f/bip-p521-schnorr.md), and the [Core reference branch `823292296d`](https://github.com/rbitcoin-org/bitcoin/tree/823292296d5f9aa67df697d483589313d7bb5458) on .NET 10 and .NET Standard 2.1.

## Script rules

- A packed66 P-521 key is 66 bytes. Bit 7 of byte 0 encodes the parity of `y`, bits 6 through 1 must be zero, bit 0 and the remaining bytes encode `x`, and `x` must be a field element less than `p = 2^521 - 1`.
- A P-521 signature is 132 bytes: packed66 `R` followed by a 66-byte big-endian scalar `s`. A 133-byte signature carries an explicit hash type other than `0x00`.
- The signature signs the BIP 342 signature message with `key_version = 0x04` and `SIGHASH_DEFAULT` semantics. Each non-empty P-521 check costs 201 units of tapscript validation weight instead of 50.
- `P521` activates the 66-byte dispatch. `ScriptVerify.Hashstone` combines `Hashcover` and `P521`. When `P521` is off, a 66-byte key keeps BIP 342's unknown-key-type behavior.
- Relay policy accepts tapscript witness items up to 133 bytes for a script containing a 66-byte push directly followed by `OP_CHECKSIG*`. Under `Hashstone`, scripts containing `OP_CHECKSHRINCS*` retain the 5,778-byte relay allowance.

P-521 Schnorr uses SHAKE256 with `libp521/v4` length-framed transcripts. See [the construction vectors](../../NBitcoin.Tests/data/p521/README.md) for the pinned CSV and Core script fixtures.

## Keys, signing, and HD derivation

```csharp
using NBitcoin;
using NBitcoin.Crypto;

using var key = P521PrivateKey.Generate();
byte[] message = System.Text.Encoding.UTF8.GetBytes("message");
byte[] signature = key.Sign(message);
bool valid = key.PubKey.Verify(message, signature);

using var master = P521ExtKey.CreateFromSeed(new byte[64]);
using var account = master
    .Derive(1851u | 0x80000000u)
    .Derive(4u | 0x80000000u);
using var child = account.Derive(0);
P521ExtPubKey watchOnly = account.Neuter();
```

`P521PrivateKey.Generate` clears the top seven bits of a 528-bit draw and rejects values outside `1..n-1`. `Sign` accepts optional 32-byte auxiliary randomness and derives the nonce deterministically from it; pass fresh random bytes when side-channel or fault hedging is wanted. `P521ExtKey` follows the `libp521/v4` HD scheme: framed SHAKE256 expansion, 64-byte chain codes, hardened and normal derivation, 32-byte key identifiers, and the 146-byte extended-key encoding. `P521ExtPubKey` derives normal children only.

This managed `System.Numerics.BigInteger` implementation is an interoperability reference and is not constant-time. Use a reviewed native implementation such as libsecp521r1 for production custody or consensus-critical validation. The official packed66 HD vectors are included in the test suite.

## P2MR transaction and wallet policy

A Hashstone P2MR policy can pair an inexpensive secp256k1 leaf with a hybrid leaf that requires both P-521 and SHRINCS:

```text
Leaf A (0xc0): 20 <32-byte Schnorr key> ac
Leaf B (0xc0): 42 <66-byte P-521 key> ad 30 <48-byte SHRINCS key> d2
```

Leaf B is `<p521> OP_CHECKSIGVERIFY <shrincs> OP_CHECKSHRINCS`. Its default witness stack is `[SHRINCS signature, P-521 signature, script, control block]`. `P521TransactionSignature` handles all seven Taproot sighash values and the optional code-separator position and annex. `HashcoverPSBT` stores P-521 partial signatures under subtype `04`, and `TransactionBuilder.AddHashcoverSpend` budgets 132 or 133 bytes for the P-521 signature.

```csharp
var flags = ScriptVerify.Hashstone;
var p521Leaf = new TapScript(new Script([
    P521PublicKey.Size, .. p521.PubKey.ToBytes(), (byte)OpcodeType.OP_CHECKSIG]), TapLeafVersion.C0);
var tree = P2MRSpendInfo.FromLeaf(p521Leaf);
var coin = new Coin(new OutPoint(uint256.One, 0), new TxOut(Money.Satoshis(100_000), tree.ScriptPubKey));
var tx = Network.RegTest.CreateTransactionBuilder()
    .AddHashcoverSpend(coin, HashcoverSpendPath.FromP2MR(p521Leaf, tree.GetControlBlock(p521Leaf)), p521, scriptVerify: flags)
    .Send(recipient, Money.Satoshis(60_000))
    .SetChange(changeAddress)
    .SendEstimatedFees(new FeeRate(2m))
    .BuildTransaction(sign: true);
```

Run the offline Hashstone wallet example with `dotnet run -c Release --project docs/examples/ShrincsWallet -- --hashstone`. It keeps synthetic outpoints, signs both the ordinary Schnorr leaf and the hybrid P-521 + SHRINCS leaf, and verifies both locally with `ScriptVerify.Hashstone`.

### Any one key, or all three

A four-leaf tree can accept each scheme alone and also offer a path that needs all three:

```text
Leaf A (0xc0): 20 <32-byte Schnorr key> ac
Leaf B (0xc0): 42 <66-byte P-521 key> ac
Leaf C (0xc0): 30 <48-byte SHRINCS key> d2
Leaf D (0xc0): 20 <32-byte Schnorr key> ad 42 <66-byte P-521 key> ad 30 <48-byte SHRINCS key> d2
```

The tree `{{A,B},{C,D}}` gives every leaf a two-hash proof, so each control block is 65 bytes. The default witness stack of leaf D is `[SHRINCS signature, P-521 signature, Schnorr signature, script, control block]`.

[`AnyOrAllWallet`](../examples/ShrincsWallet/AnyOrAllWallet.cs) builds this policy. Leaves A, B and C use the single-key overloads of `AddHashcoverSpend`. Leaf D registers the size of each signature, signs with its three keys, and returns the signatures in witness order once all of them are present:

```csharp
builder.AddHashcoverSpend(coin, path,
    [ShrincsPublicKey.StatelessSignatureSize, P521PublicKey.SignatureSize, 64], GetCombinedStack, input =>
    {
        input.SignHashcover(path, schnorr);
        input.SignHashcover(path, p521);
        input.SignHashcover(path, shrincs);
    }, ScriptVerify.Hashstone);
```

- Give leaf D its own three keys. Leaves that are not spent stay hidden behind their hashes, so a spend through D then reveals no key that can spend alone.
- Use new keys for every receive and change address. A spend publishes the keys of its leaf, so any other coin at the same address would then depend on keys that are already public.
- The tree does not rank its leaves. Satisfying any one of them is enough to spend, so asking for all three signatures is the wallet's choice and not a consensus rule. A spend through A, B or C relies on that one scheme from broadcast until it confirms.
- Leaf B needs a chain that enforces `P521`. Elsewhere a 66-byte key is an unknown key type, and BIP 342 accepts any non-empty signature for it once the script is known.

Run it offline with `dotnet run -c Release --project docs/examples/ShrincsWallet -- --any-or-all`. With one input, a P2WPKH payment and P2MR change, spends through A, B, C and D take 168, 193, 1,600 and 1,675 vB.

## SHRINCSnet

SHRINCSnet enforces the 66-byte key rules in `0xc0` leaves from [block 6990](https://github.com/shrincsnet/bitcoin-dev/blob/a4e4dbfd6bbec632e352b2138fce2a2b0635bffc/doc/p2mr-pqc.md#p-521-keys-in-tapscript). Validate its spends with `ScriptVerify.ShrincsnetHashcover | ScriptVerify.P521`. The test suite covers [two spends mined there](../../NBitcoin.Tests/data/p521/README.md), one through a script like leaf B and one through a script like leaf D.

SHRINCSnet's own leaf version `0xc4` is a different scheme, with 66-byte x-only keys and tagged SHA-512. NBitcoin does not implement it.
