# Slotforge

A 2D isometric roguelite built on **Godot 4.8 (.NET)** and the **Forge Gameplay System** plugin
([forge-godot](https://github.com/gamesmiths-guild/forge-godot) 0.5.0).

Fight a round in the pit, then pull the slot machine: three reels of abilities, then three reels of gear.
Abilities go off in different ways - some by themselves, some on a button, some when another ability is
cast, some while *you* have a status, some when an enemy *near you* has one - and statuses, elements and
ground surfaces react with each other.

## Running it

Requirements: Godot **4.8 .NET** build and the **.NET 10 SDK** (4.8's minimum for C#).

1. Open the folder in Godot 4.8 (.NET). The first build restores `Gamesmiths.Forge` 0.5.0 from NuGet.
2. Build (hammer icon), then press F5.

The Forge plugin is already installed under `addons/forge` and enabled in `project.godot`.

### Controls

| Input | Action |
| --- | --- |
| WASD / arrows | Move (along the screen axes) |
| Mouse | Aim |
| LMB, RMB, Q, E, R, F | Button abilities (LMB starts as Slash) |
| Space | Dash |
| Tab | Character sheet: live attributes, gear, abilities and their triggers |
| 1 / 2 / 3 or click | Take a reel's card |
| Z / X / C | Hold a reel |
| R | Respin the reels that are not held (costs gold) |
| Enter | Deal again after a defeat |

### The slot machine

- Pick one card per pull. Each payout is two pulls: abilities, then gear.
- **Pair** (two reels of the same school): the matching ability arrives one level higher; matching gear pays gold.
- **Jackpot** (three of a school): you take all three.
- Luck and the round number shift the reels toward rarer cards. Picking an ability you own levels it up (max 5).

## What is in it

| | Count | Where |
| --- | --- | --- |
| Status effects | 49 | `src/core/Statuses.cs` |
| Reactions (status x element x surface rules) | 21 | `src/core/Combat.cs` |
| Ground surfaces | 7 | `src/core/Surfaces.cs` |
| Player abilities | 94 | `src/content/PlayerAbilities.cs` |
| Gear pieces (39 carry their own ability) | 59 | `src/content/GearLibrary.cs` |
| Enemy types + boss | 9 + 1 | `src/content/EnemyLibrary.cs` |
| Rounds in the demo level | 6, then it loops harder | `src/content/EnemyLibrary.cs` |

### Ability triggers

| Trigger | Example | Forge mechanism |
| --- | --- | --- |
| Automatic | *Spark* zaps the nearest enemy | activated by the world whenever its cooldown effect has run out |
| Button | *Fireball*, *Tidal Orb* | `AbilityHandle.TryActivate` on input, energy cost effect |
| After another ability | *Pyroclasm* after any Fire cast, *Echo* recasts your last spell | `AbilityTriggerData.ForEvent` on `event.cast.*` |
| When you gain a status | *Antibody* when you are Poisoned | `ForEvent` on `event.status.gained.*`, raised by the status effect's `RaiseEventEffectComponent` |
| While you have a status | *Fire Dancer* while you are Burning | `AbilityTriggerData.ForTagPresent` on the status tag |
| Nearby enemy has a status | *Ice Pick* at a Frozen enemy, *Conductor* at a Wet one | `ForEvent` on `event.sense.*`, raised by the world's proximity scan |
| On an event | kill, crit, damage taken, a specific reaction, round start, low health | `ForEvent` |
| Passive | *Glass Cannon* | infinite effect with level-scaled modifiers |

### A few of the combinations

- **Wet** + Lightning -> *Conduct*: the target is Electrified and the bolt jumps to every other Wet enemy.
- **Wet** + Cold -> *Flash Freeze*. **Frozen** + Physical -> *Shatter* for double damage and ice shards.
- **Chilled** x4 rolls into Frozen; Frozen thaws into Wet (so it can be frozen or conducted again).
- **Oiled** + Fire -> *Conflagration*. Fire spreads across oil on the ground; braziers light it for you.
- **Poisoned** x3 + Fire -> *Toxic Blast*. Poison gas on the ground explodes when lit.
- **Bleeding** + Poison -> *Septic*; + Fire -> *Cauterize*.
- **Dazzled** + Shadow -> *Eclipse*. **Hexed/Doomed** + Radiant -> *Purge*. **Unstable** x5 -> *Detonation*.
- Weapon coatings make every Physical hit apply an element, so martial builds can start any of the above.
- Stuns, freezes and knockdowns leave the target *Steadfast* for a moment - no stun-locks, either way.
- Surfaces hit everyone, you included. Several abilities and gear pieces want you Burning, Wet, Chilled or Poisoned.

## How Forge is used

Nothing in the game changes an attribute, tag or cooldown except through Forge.

- **Entities** - `Actor` (a `Node2D`) implements `IForgeEntity` directly and is ticked by `World.Step`.
- **Attributes** - one `CombatAttributes` set: health, ward, energy, power, armor, crit, per-element power and resistance...
- **Statuses** - each `StatusDef` becomes an `EffectData`: duration and stacking rules, modifiers, a periodic
  `CustomExecution` for damage over time, `ModifierTagsEffectComponent` for the status and state tags,
  `TargetTagRequirementsEffectComponent` for immunity and blocking, `RemoveOtherEffectComponent` for opposites,
  `StackThresholdEffectComponent` (Chilled x4 -> Frozen), `AdditionalEffectsEffectComponent` (Hasted -> Lethargic),
  `RaiseEventEffectComponent` for triggers, and a cue per status.
- **Damage** - one instant effect with a `CustomExecution` that reads a context packet (`ApplyEffect<TData>`).
- **Abilities** - each `AbilityDef` becomes an `AbilityData` with a cooldown effect (its duration is attribute-based on
  Cooldown Reduction), a cost effect, trigger data and a behaviour.
- **Gear** - one infinite effect per piece: modifiers + `GrantAbilityEffectComponent` + tags. Unequip = remove the effect.
- **Tags** - `forge_tags.tres` (a `ForgeTagsSource`, editable in the plugin's Tags dock). It is generated from the
  content tables: `godot --path . --headless -- --gen-tags`.

## Command line

Flags go after `--`:

| Flag | Effect |
| --- | --- |
| `--selftest` | Headless. Exercises every status, reaction, surface rule, ability, gear piece and enemy (651 checks). |
| `--inputtest` | Drives the game with synthetic keyboard and mouse events and checks it responds. |
| `--demo` | A bot plays and saves screenshots (`--shots=DIR`, `--demo-time=SECONDS`, `--demo-health=N`). |
| `--gen-tags` | Rewrites `forge_tags.tres` from the content tables. |
| `--seed=N` | Fixes the random seed. |

## Notes

- All art is drawn in code (`_Draw`); there are no image or audio assets.
- Balance has been tuned against the bot and the self-test, not against human playtesters.
- `addons/forge` is the unmodified plugin (MIT, © Gamesmiths Guild).
