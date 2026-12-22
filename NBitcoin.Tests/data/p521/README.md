# P-521 and Hashstone fixtures

`test-vectors.csv` is the 19-row `bip-p521-schnorr` vector file from
`rbitcoin-org/bips` at `e763b36efe1c661eb56c678a6bf3048065a2375f`
(`bip-p521-schnorr/test-vectors.csv`). SHA-256:
`7a8be2e7eb2e11489282696bf7a7e332ca7c255bac942debf3c8cb4c6b1bef32`.

`pq_script_assets.json` contains the 49 P-521 script cases extracted from
`rbitcoin-org/bitcoin` at
`823292296d5f9aa67df697d483589313d7bb5458`
(`src/test/data/pq_script_assets.json`). It includes the 44 `p521/` cases and
the five `p2mr/` P-521 cases, with 23 successes and 26 expected failures.
SHA-256:
`fd1839e57b7d592f1549859078e48fa38786fc421a043a4a903f845e994c96cf`
(canonical LF bytes).

`hd-vectors.txt` contains the 18 `libp521/v4` packed66 HD vectors from
`Roasbeef/libp521` at
`848ce8e45789d1e3e310203b5d0944752354abce`
(`testdata/packed66/hd.txt`), covering master generation, hardened and normal
child derivation, public derivation, chain codes, key identifiers, and the
146-byte extended-key encoding. SHA-256:
`77bb13926e6fa9b60f2087e01bcd54970d635b34ebcbd29412dff3fef37ddf10`.

`shrincsnet-spends.json` contains two transactions mined on SHRINCSnet, which
enforces these rules from block 6990. Each entry has the raw transaction and
the serialized output it spends. Both spend the same two-leaf P2MR script:
[`1ed86b52...`](https://mempool.shrincsnet.com/tx/1ed86b52fdcca7755b67f5172730cd17529c4e856393b7a6593bda6ab9a57929)
in block 6998 through `<p521> OP_CHECKSIG`, and
[`dd64b4a8...`](https://mempool.shrincsnet.com/tx/dd64b4a8b091b58b6ddba4442dc64e1854e932b57c7ed6ce528245dd5e11db4b)
in block 6999 through
`<schnorr> OP_CHECKSIGVERIFY <p521> OP_CHECKSIGVERIFY <shrincs> OP_CHECKSHRINCS`.
SHA-256:
`a48c7ef32a561bf428974c6b4729931533c367f9196e39b3eae82d5e827e1890`
(canonical LF bytes).

The tests check SHAKE256, every official sign/verify vector, the 49 script
results including inactive-deployment behavior, the mined spends, P-521
transaction sighashes, `libp521/v4` extended-key vectors and round trips, PSBT
partials, descriptors, builder fee sizing, relay limits, and the offline wallet
examples.
