# Player — local rules

Map: `docs/map/player-net.md`. Before changing an RPC: `docs/SECURITY.md`; the RPC registry is its section 14.

- Order in a handler: rate budget, cheap argument checks (`math.isfinite`, range, length), then lookups, then the effect.
- The server integrates movement in `FixedUpdate` with its own clock; nothing is integrated per incoming call.
- A refused edit still gets a result reply, so the client's pending queue stays in order.
- A new or changed RPC updates its row in `docs/SECURITY.md` section 14 in the same commit.
- `PlayerItemLedger` is session-only until a stable player identity exists; do not present it as persistent.
- Logic inside a `NetworkBehaviour` cannot be tested in EditMode: extract pure helpers (as `RateBudget`, `JumpChargeLimit`) and test those.
