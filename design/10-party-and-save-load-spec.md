# Party, Squad Management & Versioned Save/Load Spec

Lanternfall cells keep a shared roster, seals, and stash, then write that
state through a versioned save envelope. Python (`prototype/party.py`,
`prototype/save_load.py`) is the reference. C# (`Party.cs`, `SaveLoad.cs`)
must match `tests/party_save_parity_fixtures.json`.

Character objects stay in `character.py` / `Character.cs`. Serialized
member state lives in self-contained `MemberSnapshot` records. Adapters
may read existing Character fields; they do not change Character.

## 1. Cell party

A `CellParty` holds:

| Field | Meaning |
|---|---|
| `max_size` | Roster cap. Default `4`. Configurable `1–6`. |
| `members` | Ordered `PartyMember` list. |
| `leader_id` | Current leader. Must name a roster member. |
| `seals` | Shared Lanternate seals (currency). Integer `>= 0`. |
| `shared_stash` | Shared item ids. |
| `notes` | Free-text cell notes. |
| `flags` | String flags (`tending_success`, case markers, …). |

Each `PartyMember` has `id`, `name`, `role`, `formation_slot`
(`front` / `mid` / `rear`), `active`, and a `MemberSnapshot`.

The campaign hub does not keep a second roster. `CampaignHubState`
reads and writes this `CellParty`, including the overlapping `notes`
and shared stash fields.

Roster operations:

- `add_member` rejects a full roster, a duplicate id, or an unknown slot.
- `remove_member` drops the entry. If the leader leaves, the first
  remaining member becomes leader. An empty roster clears `leader_id`.
- `set_leader` requires a current member id.
- `set_formation` assigns `front`, `mid`, or `rear`.
- `swap_order` exchanges two roster indices.
- `add_seals` / `spend_seals` reject negative amounts and overspend.
- `transfer_stash_item` moves one item id between the shared stash and a
  member's snapshot inventory, or between two members.

## 2. Assist and group tests

All tests use the standard d100 roll-under engine: success when
`roll <= target`, **01** is a critical success when it also beats the
target, and **100** is always a failure. Degrees are whole tens of
margin.

`resolve_assisted_test(lead_target, roll, qualified_assistants, modifier=0)`:

```
assist_bonus = min(20, 10 × min(2, qualified assistant count))
target = lead_target + modifier + assist_bonus
```

At most two qualified assistants count. Extra names do not raise the
bonus past `+20`.

`resolve_group_test(member_targets, rolls, modifier=0)` rolls each
member against `target + modifier`. The group succeeds when at least
`ceil(n / 2)` members succeed. The result records overall pass/fail,
pass count, required count, net degrees
(`sum(DoS) − sum(DoF)`), and per-member outcomes.

## 3. Rest and recovery

`apply_rest(party, kind, tending_success=False)` affects **active**
members only.

| Rest | Effect |
|---|---|
| `short` | Fatigue −1, clamped at 0. |
| `long` | Fatigue set to 0. Lightly wounded members heal 1 wound, or 2 if `tending_success` is true. Spent Lantern-Sparks refill to `fate_max`. Burned Sparks (`fate_max` already reduced) stay burned. |

Lightly wounded means `0 < wounds < max_wounds` and
`critical_damage < 5`. Downed or dead members do not heal.

## 4. Save schema v2

`CURRENT_SCHEMA_VERSION = 2`. The envelope is:

```
schema_version, campaign_id, slot_name, saved_at_utc,
checksum, payload
```

`saved_at_utc` is a caller-supplied ISO-8601 string so Python and C#
hashes stay deterministic.

`payload` contains:

- `party` — the `CellParty` dict
- `investigation_state` — Subtlety, Influence, and case-board fields
  from the investigation engine (`subtlety`, `influence`, clues, leads,
  heat, clock, …)
- `world_flags` — string flags
- `encounter_log` — ordered encounter records
- `campaign` — campaign progress blob (`campaign_id`, phase, hub, case
  progress, …). Empty object when no campaign is active.
- `shell` — UI shell blob (`shell_screen`, `seed`, `rng_state`, battle
  restore fields, …). Empty object when the save is not a shell session.

Campaign and shell state are first-class payload sections. They are no
longer stashed inside `encounter_log`.

## 5. Canonical checksum

The checksum is the lowercase hex SHA-256 of the canonical UTF-8 JSON
of `payload` only.

Canonical JSON rules, shared by both engines:

1. Object keys sorted by Unicode code point.
2. No insignificant whitespace.
3. Arrays keep caller order.
4. Strings escape `"`, `\`, and control characters; non-ASCII stays UTF-8.
5. Integers, booleans, and null use standard JSON tokens.
6. Payload numbers are integers. Floats are rejected so hashes cannot drift.

`serialize_save` writes the checksum. `deserialize_save` recomputes it
and rejects a mismatch.

## 6. Validation and migration

Structured errors:

| Code | When |
|---|---|
| `malformed_json` | Text is not a JSON object. |
| `missing_field` | A required envelope or payload field is absent. |
| `unsupported_schema` | `schema_version > 2`. |
| `checksum_mismatch` | Stored checksum does not match the payload. |
| `invalid_slot` | Slot name fails `^[a-zA-Z0-9_-]{1,48}$`. |
| `invalid_save` | A numeric field is non-integer or outside 32-bit range. |

`migrate_save_data` upgrades schema `0` (or a missing version) to v1,
then v1 to v2. A stored v1 file must include a non-empty checksum, and it
must match its payload before migration; a missing or empty v1 checksum is
`missing_field`. Schema 0 files still mint a fresh checksum during migration.
`SaveSlot` recomputes the checksum over the payload it writes. Slot-name
matching uses end-of-string (`\z` / `\Z`) so a trailing newline is rejected. A legacy flat `characters` array plus `currency` becomes
`payload.party` with generated member ids, shared seals, and default
investigation state. A v1 payload lifts `campaign` and `shell` blobs out
of `encounter_log` into the top-level sections and strips those stash
entries from the log. Version `2` passes through. Future versions fail.
A migrated v1 shell that only has `rng_calls` still loads; new shell
saves persist `rng_state` as one unsigned 32-bit integer.

## 7. Disk slots

`save_slot`, `load_slot`, `list_slots`, and `delete_slot` operate in a
caller-supplied directory. Writes go to a temp file, then replace the
slot file. Slot names are validated before any path join. Failures
return structured `{ok: false, error, code}` results.

## 8. Parity

Both engines load `tests/party_save_parity_fixtures.json` and must agree
on roster results, assist/group tests, rest, migration, and canonical
payload checksums.
