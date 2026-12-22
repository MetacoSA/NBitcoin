# Hashcover transactions and PSBTs

The Hashcover drafts define the on-chain P2MR script path and the three CHECKSHRINCS opcodes. Hashstone adds 66-byte P-521 keys to the tapscript signature opcodes. NBitcoin provides transaction building and PSBT transport for those drafts on .NET 10 and .NET Standard 2.1. Select the draft rules explicitly. For SHRINCSnet, use `Bitcoin.Instance.Shrincsnet` and `ScriptVerify.ShrincsnetHashcover`, and add `ScriptVerify.P521` for scripts with P-521 keys. For the Hashstone draft, use `ScriptVerify.Hashstone`.

## Plan and sign a payment

Create each P2MR leaf as a `TapScript`, then build its tree with `P2MRSpendInfo.FromLeaf` and `P2MRSpendInfo.Combine`. Derive the address with `tree.GetAddress(network)`. Select a script leaf and create its spend path with `HashcoverSpendPath.FromP2MR(leaf, tree.GetControlBlock(leaf))`. The control block proves inclusion of the selected leaf. `HashcoverSpendPath.FromTaproot` works with a P2TR script path and a Taproot control block.

```csharp
Network network = Bitcoin.Instance.Shrincsnet;
const ScriptVerify flags = ScriptVerify.ShrincsnetHashcover;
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

The finalizer can validate scripts with an annex. Relay policy treats annexes as nonstandard. The reference node limits tapscript argument items to 80 bytes for relay. SHRINCSnet increases that limit to 133 bytes for scripts that push a 66-byte P-521 key directly before an `OP_CHECKSIG*` opcode, and to 5,778 bytes for scripts containing a CHECKSHRINCS opcode. Connect to a node with the intended rules and confirm its admission policy. [Reference relay policy](https://github.com/bitcoin-hashcover/bitcoin/blob/f546324fd461e0794273c7cbe0f2c5e1cf1195ce/src/policy/policy.cpp) · [SHRINCSnet relay policy](https://github.com/shrincsnet/bitcoin-dev/blob/a4e4dbfd6bbec632e352b2138fce2a2b0635bffc/src/policy/policy.cpp)

## Experimental transport format

The current Hashcover drafts leave PSBT transport open. NBitcoin uses [BIP174 proprietary input fields](https://bips.dev/174/#proprietary-use-type) in both PSBT versions. Each key begins with `fc 12`, then the 18 ASCII bytes of `NBitcoin/Hashcover`, a one-byte subtype, and one byte for the proprietary format version, currently `01`. The subtype is encoded as a CompactSize.

| Subtype | Key data after format version | Value |
| --- | --- | --- |
| `01` path | 32-byte SHA-256 of the entire value | Type byte (`01` for P2TR or `02` for P2MR), 4-byte little-endian control-block length, 4-byte little-endian script length, control block, script, optional annex |
| `02` Schnorr signature | 32-byte path ID, 4-byte little-endian code-separator position, 32-byte x-only public key | BIP342 signature with optional sighash suffix |
| `03` SHRINCS signature | 32-byte path ID, 4-byte little-endian code-separator position, 48-byte SHRINCS public key | CHECKSHRINCS signature with optional sighash suffix |
| `04` P-521 signature | 32-byte path ID, 4-byte little-endian code-separator position, 66-byte packed66 P-521 public key | P-521 tapscript signature with optional sighash suffix |

Use `ffffffff` for a script without an executed code separator. The verifier obtains the leaf version from the control byte and checks the path against the spent output. Other PSBT tools can round-trip these proprietary fields as opaque data. Tools need the format to contribute partial signatures or construct the witness. The on-chain witness and the PSBT final-witness field use their existing formats.
