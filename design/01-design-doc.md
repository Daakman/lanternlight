# Design Document — Phase 0

## Pitch

A grim, investigation-driven tactical RPG. You play one to four
**Acolytes** attached to a senior **Magister** (a senior investigator) who hunts the Fall, cults of the Other-Kin, and Hollow corruption across a
decaying, fanatical sector. Missions mix interrogation, evidence-gathering,
and lethal turn-based combat — and every "success" risks corruption,
fracture, or making a worse enemy than the one you purged.

## Pillars

1. **Investigation before violence.** Combat is a tool, not the whole game.
   Clues, interrogations, and choices gate access to better endings.
2. **Original dice, readable results.** Every check is a d100 roll-under
   against a visible target number. Players always know *why* they failed.
3. **Consequences persist.** Corruption, fracture, wounds, lost gear, and
   reputation carry between missions. Death is permanent; Lantern-Sparks are rare.
4. **Party of strangers.** Acolytes start as acquaintances at best. Trust,
   rivalry, and suspicion are mechanics, not just flavour.
5. **Original setting, familiar shape.** Same genre grammar, new names,
   places, factions, and story. All names, factions, and text are original
   to Vesper Inquest; nothing is taken from any third-party work.

## Players & session shape

- **1–4 players**, PC. Solo first (Phase 2), hot-seat/local co-op later.
- A "retinue" of up to 4 acolytes shares a Magister and a case file.
- Session shape: briefing → hub/investigation → tactical confrontation(s)
  → debrief with consequences. First adventure: one hub, one confrontation.

## Combat (Phase 3 3D, Phase 2 tabletop-grid prototype)

Turn-based, grid/tile tactical. Initiative per round; each character gets
an activation (move + action, with limited bonus actions). Range bands
(short / normal / long), cover, called shots, weapon damage + penetration
vs. armour, dodge/evade via Agility. All resolution uses the Phase 1
dice engine — no separate combat math.

## Progression

Career-path ranks (Phase 0 data: `data/careers.json`). Experience is
earned from objectives, clues found, and interrogations — not just kills.
Advances follow increasing cost thresholds per characteristic/skill.
Talents, traits, and flaws are defined in `data/` in later phases.

## Tone & content

Grimdark, bureaucratic horror. Violence is ugly and survivable only with
prep. Avoid gratuitous gore as a design goal; consequences > shock value.
Rating target: mature. No children as playable characters or victims.

## Engine: Godot 4 vs Unity (plain-English summary)

| | Godot 4 | Unity |
|---|---|---|
| Cost | Free, open-source | Free tier exists, but licensing rules change and can bite |
| Language | GDScript (Python-like) or C# | C# |
| 3D | Good enough for low-poly tactical RPG | Excellent, bigger asset ecosystem |
| Assets | Smaller marketplace | Huge Asset Store (tempting, but many assets are other people's IP — vet carefully) |
| Fit here | **Recommended** — data-driven, tile-tactical, no licensing risk | Viable if you already know C# |
| Risk | Smaller community help | Overkill for a tile-tactical game |

Decision deferred until Phase 1 completes; the data files are engine-agnostic
JSON either way. Neither engine is installed on this machine yet.
