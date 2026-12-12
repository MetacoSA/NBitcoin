# Hashcover transaction fixtures

`hashcover-p2mr.json` contains the three records with comments matching
`p2mr/shrincs:*` from the [Hashcover script assets at `81b42da`](https://github.com/bitcoin-hashcover/bitcoin/blob/81b42da2ec52a6f0a7514cc5867e3a6d68ec232b/src/test/data/pq_script_assets.json).
The records exercise valid stateful and stateless signatures and an invalid
signature. Each uses a depth-one P2MR proof. The test attaches the supplied
witness to the transaction and verifies its input against the serialized prevout.

The fixture data is distributed under the [MIT license](LICENSE).
