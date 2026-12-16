# SHRINCS draft test vectors

`keygen.csv` and `signatures_valid.csv` were generated with `make vectors`
from revision `9a04e765197b8699ba694a9e4be7e29d257aae34` of
the [SHRINCS reference repository](https://github.com/SHRINCS/shrincs-bip/tree/9a04e765197b8699ba694a9e4be7e29d257aae34).
That revision specifies SHRINCS draft version 0.2.0. The draft document is
available under CC0-1.0 or MIT.

The upstream repository tracks the SHA-256 fingerprints of its generated
CSV files. The generated CRLF files matched the following fingerprints
before their line endings were normalized to LF for this repository.

| File | Upstream SHA-256 (CRLF) |
| --- | --- |
| `keygen.csv` | `bb95274a3fdcca72c7743fe0f4336827e62bab92f8a048320edacfc0548f672a` |
| `signatures_valid.csv` | `d63891b6bbc7076b8e7b2b7e8c8e6a8ed346d45f1b2f77c2d37f49a9e21c364a` |

The six key generation vectors cover both balanced and unbalanced stateful tree
shapes. The six signing vectors cover both signature paths, including stateful
leaf depths 65 and 255. An empty `state_ctr` selects stateless signing and
an empty `opt_rand` selects deterministic signing.

`signatures_supplemental.csv` records the SHA-256 digests of three additional
signatures. The inputs cover a balanced tree with a 255-byte context, the
last leaf of a depth-255 unbalanced tree, and hedged stateless signing.
The Python reference at the revision above and [noble-post-quantum at
revision `666468b7800778af881ef571e4931dbf4a7e4bb6`](https://github.com/paulmillr/noble-post-quantum/tree/666468b7800778af881ef571e4931dbf4a7e4bb6)
produced identical serialized keys and signatures for each input.

For the noble check, resolve `@noble/hashes/*.js` imports to the corresponding
`src/*.ts` files from [noble-hashes revision
`19bc5c3565b4f63adcda5c939baaf43abfcfc9bc`](https://github.com/paulmillr/noble-hashes/tree/19bc5c3565b4f63adcda5c939baaf43abfcfc9bc).
That revision exports `_keccakP1600BI`, which the pinned noble-post-quantum
module imports at load time. The published `@noble/hashes` 2.5.0 package in
its lockfile lacks that export. The draft SHRINCS path uses SHA-256.

To reproduce the supplemental digests, run this from the upstream Python
checkout with the path to the supplemental CSV as the first argument.

```python
import csv
import hashlib
import sys
from impl.shrincs import shrincs_keygen, shrincs_sign

with open(sys.argv[1], newline="") as vectors:
    for row in csv.DictReader(vectors):
        seed, structure, message, ctx = (
            bytes.fromhex(row[column]) for column in ("seed", "structure", "message", "ctx")
        )
        secret_key, _ = shrincs_keygen(seed, structure)
        counter = int(row["state_ctr"]) if row["state_ctr"] else None
        randomness = bytes.fromhex(row["opt_rand"]) if row["opt_rand"] else None
        signature = shrincs_sign(message, ctx, secret_key, counter, randomness)
        assert hashlib.sha256(signature).hexdigest() == row["signature_sha256"], row["name"]
```

`signatures_verify_only.csv` contains a synthetic FXMSS path for depth 65
with leaf index `2**64 - 1`. Its signature prefix contains the header and
WOTS+C signature. The omitted authentication path is the sequence of
1,040 bytes `i % 256` for `i` starting at zero. This exercises verifier
address handling beyond the supported key-generation depths for balanced
trees.

The pinned Python reference generated the leaf with `wots_c_pubkey_gen`
using height 190, shape 0, depth 65, a secret seed containing bytes 0 through
15, and the public seed from the CSV. At each level `j`, it hashes the
current node and authentication node with `H` and
`FxmssTree(191 + j, leaf_index >> (j + 1))`. The current node goes on the
left if bit `j` of the index is zero. The resulting stateful root completes
the public key. The randomizer contains bytes 48 through 63.
The reference produces the remaining prefix with `wots_c_sign` over the
`H_msg_sf` digest of the context-bound message and verifies the assembled
signature with `shrincs_verify`.

`signatures_invalid_wots_c.csv` contains the first `invalid_wots_c_constant_sum`
vector from the [upstream negative-vector generator at revision
`aafa15186df6df598470deded41cf06d5a2ae5b1`](https://github.com/SHRINCS/shrincs-bip/blob/aafa15186df6df598470deded41cf06d5a2ae5b1/tools/gen_test_vectors.py).
The signature uses chains valid for its grinding counter, whose chain
indices fail the required constant sum. To reproduce the row, call
`invalid_wots_c_constant_sum(Fixture(SIGNATURES_VALID_TEST_VEC_INPUTS[0]))`
from that revision's `tools.gen_test_vectors` module and write the
`pubkey`, `message`, `ctx`, and `signature` fields in hex.

## Run the full upstream verifier suite

In a checkout of the negative-vector generator revision above, run
`python -m tools.gen_test_vectors`. From the NBitcoin repository root, pass
the generated `vectors` directory to the .NET 10 verification example.

```sh
dotnet run -c Release --file docs/examples/VerifyShrincsVectors.cs -- /path/to/shrincs-bip/vectors
```
