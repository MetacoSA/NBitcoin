# Hashcover transactions and PSBTs

NBitcoin's `Hashcover` APIs transport P2MR and Taproot script paths, including [Hashstone C2](hashstone.md) leaves, on .NET 10 and .NET Standard 2.1. On the restarted SHRINCSnet use `Bitcoin.Instance.Shrincsnet`, `TapLeafVersion.C2` and `ScriptVerify.ShrincsnetHashstone`. Pass this profile explicitly to the builder, combiner, finalizer and extractor. The original defaults target the earlier CHECKSHRINCS drafts.

## Plan and sign a payment

Create each P2MR leaf as a `TapScript`, then build its tree with `P2MRSpendInfo.FromLeaf` and `P2MRSpendInfo.Combine`. Derive the address with `tree.GetAddress(network)`. Select a script leaf and create its spend path with `HashcoverSpendPath.FromP2MR(leaf, tree.GetControlBlock(leaf))`. The control block proves inclusion of the selected leaf. `HashcoverSpendPath.FromTaproot` works with a P2TR script path and a Taproot control block.

```csharp
Network network = Bitcoin.Instance.Shrincsnet;
const ScriptVerify flags = ScriptVerify.ShrincsnetHashstone;
var builder = network.CreateTransactionBuilder()
    .AddHashcoverSpend(fundingCoin, path, shrincsPrivateKey, scriptVerify: flags)
    .Send(recipient, amount)
    .SetChange(changeAddress)
    .SendEstimatedFees(new FeeRate(2m));
Transaction signed = builder.BuildTransaction(sign: true);
```

The convenience overloads satisfy scripts that take a single Schnorr, P-521 or SHRINCS signature. Supply other inputs with the regular builder APIs. For a more general script, supply a callback that signs into the PSBT and a callback that returns the ordered witness arguments using the required partial signatures or other data. Register the largest expected size of every stack item. The builder includes the leaf, proof, annex and CompactSize overhead and rejects final witnesses larger than the estimate. The SHRINCS key overload budgets up to the stateless signature length even when a state provider is supplied.

`SignHashcover` supports all defined Taproot sighash modes and takes the opcode position of an executed `OP_CODESEPARATOR` when needed. The default SHRINCS signature is stateless. Supply an `IShrincsState` only when the signer can durably reserve a leaf and prevent rollback or reuse. [State and restore requirements](shrincs.md)

## Exchange and finalize PSBTs

Use PSBT v0 or v2. Create the PSBT from the unsigned transaction, then add all spent outputs. The signer needs each prevout's exact script and amount. Independently validate the prevouts and approve the transaction outputs, fee, sighash and selected leaf before signing. A coordinator-supplied witness UTXO contains a script and amount but does not prove that the outpoint exists or that the amounts match the chain.

Add advertised paths with `PSBTInput.AddHashcoverPath`. Signers can call `SignHashcover` on separate copies and exchange the partial PSBTs. `CombineHashcover` makes a new PSBT after checking the matching transaction, prevouts, declared sighashes, known Hashcover fields and signatures. Get each partial signature by path, key and code-separator position with `GetHashcoverSignature`. The caller orders those signatures and any other arguments to satisfy the script. `FinalizeHashcover` builds and verifies the witness, clears the Hashcover fields for that input and writes its standard final-witness field. `ExtractHashcoverTransaction` checks all final witnesses using the selected rules.

The finalizer can validate scripts with an annex. Relay policy treats annexes as nonstandard. The [SHRINCSnet node](https://github.com/shrincsnet/bitcoin-dev/blob/8067cc7d2e93995eff81c93a8f2fd43a24282ccf/src/policy/policy.cpp) allows witness arguments up to 5,778 bytes in C2 leaves. Confirm the node enforces C2 before funding an address.

## Experimental transport format

The current Hashcover drafts leave PSBT transport open. NBitcoin uses [BIP174 proprietary input fields](https://bips.dev/174/#proprietary-use-type) in both PSBT versions. Each key begins with `fc 12`, then the 18 ASCII bytes of `NBitcoin/Hashcover`, a one-byte subtype, and one byte for the proprietary format version, currently `01`. The subtype is encoded as a CompactSize.

| Subtype | Key data after format version | Value |
| --- | --- | --- |
| `01` path | 32-byte SHA-256 of the entire value | Type byte (`01` for P2TR or `02` for P2MR), 4-byte little-endian control-block length, 4-byte little-endian script length, control block, script, optional annex |
| `02` Schnorr signature | 32-byte path ID, 4-byte little-endian code-separator position, 32-byte x-only public key | BIP342 signature with optional sighash suffix |
| `03` SHRINCS signature | 32-byte path ID, 4-byte little-endian code-separator position, 48-byte SHRINCS public key | SHRINCS tapscript signature with optional sighash suffix |
| `04` P-521 signature | 32-byte path ID, 4-byte little-endian code-separator position, 66-byte packed66 P-521 public key | P-521 tapscript signature with optional sighash suffix |

Use `ffffffff` for a script without an executed code separator. The verifier obtains the leaf version from the control byte and checks the path against the spent output. Other PSBT tools can round-trip these proprietary fields as opaque data. Tools need the format to contribute partial signatures or construct the witness. The on-chain witness and the PSBT final-witness field use their existing formats.
