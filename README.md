# Chaos Is Hard

A BepInEx mod for **Flipping is Hard** that applies short, self-reverting troll effects to
Flippy: shrink, grow, break the phone, jump between checkpoints, mess with gravity and more.
Every effect has its own key, duration and strength.

It is built for streaming. Each effect is fired by a configurable key, which is all
Tikfinity, StreamerBot, Loupedeck and friends need to hand control of your run over to chat.
There is no network code in the mod itself.

## Effects

| Effect | Default key | Default | What it does |
|---|---|---|---|
| `tiny` | Numpad 1 | 0.35x, 10s | Shrinks Flippy. **Host only** in `Shared` mode; per-player in `Personal`. |
| `huge` | Numpad 2 | 2.5x, 10s | Makes Flippy enormous. **Host only** in `Shared` mode; per-player in `Personal`. |
| `break` | Numpad 3 | 6s | Shatters phones and holds them broken. Duration `0` lets the game repair them on its own schedule. |
| `checkpoint_up` | Numpad 4 | instant | Teleports up to a higher unlocked checkpoint. |
| `checkpoint_down` | Numpad 5 | instant | Teleports down to a lower unlocked checkpoint. |
| `gravity_high` | Numpad 6 | 2.5x, 10s | **HIGH GRAVITY**: pulls Flippy down harder. Does not change its mass. |
| `gravity_low` | Numpad 7 | 0.25x, 10s | Floaty gravity. |
| `reverse_controls` | Numpad 8 | 15s | Inverts the movement controls. |
| `vibrate` | Numpad 9 | 8s | The help beam's buzz, without the beam: continuous shake plus the beam's own hop impulses. |
| `no_jump` | Numpad / | 8s | Blocks jumping. |
| `no_air_control` | Numpad * | 10s | Removes air control. |
| `slowmo` | Numpad - | 0.5x, 8s | Slow motion. **Host only**, and refused entirely in `Personal` mode. |
| `speedup` | Numpad + | 1.75x, 8s | Fast forward. **Host only**, and refused entirely in `Personal` mode. |
| `freeze` | F1 | 3s | Locks Flippy in place mid-air and ignores input. Very aggressive, keep it short. |
| `moon_jump` | F2 | 1.8x, 10s | Multiplies jump force. Shared tuning. |
| `ice` | F3 | 0.2x, 12s | Cuts angular damping, Flippy slides everywhere. Shared tuning. |
| `spin` | F4 | 3x, 8s | Multiplies torque. Shared tuning. |
| `heavy` | F5 | 4x, 12s | **HEAVY (MASS)**: Flippy weighs more and hits harder. Gravity is left alone, so it does not fall any faster. |
| `light` | F6 | 0.15x, 12s | Flippy weighs almost nothing. |
| `drag` | F7 | 3, 10s | Thick air: linear damping, moves as if through syrup. |
| `feather` | F8 | 0.25x, 12s | Caps fall speed. Shared tuning. |
| `bouncy` | F9 | 0.9, 12s | Turns Flippy into a rubber ball. Magnitude is the restitution. |
| `long_jump` | F10 | 2.5x, 10s | Multiplies the horizontal part of the jump. |
| `player_collisions` | F11 | 20s | Bumper cars: players stop walking through each other. |

Note that F5–F12 are also used by the TAS tool and the trainer. If you run those at the same
time, rebind one side or the other in the menu.

Other keys: **Insert** opens the settings menu, **Numpad 0** reverts everything right now
(panic), **Numpad .** dumps diagnostics to the log.

## The menu

**Insert** opens an in-game menu. It has six pages:

| Page | What is on it |
|---|---|
| `EFFECTS` | on/off, key, duration and strength for every effect |
| `SPIN` | torque strength, spin cap, angular damping, per-axis phone torque, error margin, and the game's spin speed to torque table |
| `JUMP` | jump forces, cooldown, buffer and the anti wall-jump windows |
| `AIR` | terminal velocity and the air control settings |
| `GLOBAL` | session mode, cooldown, retrigger, host sync, size side effects, key binds |
| `PRESETS` | saved settings, see below |

Changes apply immediately and are saved when you close it.

```
↑↓  move between rows        Tab      next field on the row (Shift+Tab back)
←→  change the value         Enter    toggle, or rebind when on a key field
Del default the field        Q/E      previous / next page        Insert   close
```

Hold **Shift** while pressing ←→ to move in bigger steps.

The mouse works too: hovering a row picks it up, clicking a field selects it, and **the wheel
over any number changes it** — quicker than aiming at the `‹ ›` arrows a selected number grows,
which are there for anyone who would rather click. A number under the cursor takes the wheel
first, so the list only scrolls when you are not pointing at one. Both routes run the same
code, so it does not matter which you use.

None of that goes through IMGUI's own widgets. `GUI.Button` and `GUI.TextField` are stripped
in this IL2CPP build and crash the game, so every control is a label on a filled rectangle
with a hit test underneath, and keys are read through the Input System in `Update` like the
rest of the mod.

While the menu is open, effect hotkeys are off and the game stops reacting to the keyboard —
the arrow keys move the selection, not Flippy. That goes through the game's own `BlockInput`
and jump-block list rather than disabling the keyboard device, because disabling the device
would also cut off the menu's own input. It is re-asserted every frame, so respawning with
the menu open does not free the controls.

Closing is bound to the menu key rather than Escape, so it cannot open the game's pause menu
underneath. Escape only cancels a key rebind.

## Who gets hit

What reaches other players is decided by whether the game itself has a networked path for
it. The mod sends nothing of its own, so this is not a preference — it is the whole list.

**Reaches everyone when you host:**

| Effect | How |
|---|---|
| `tiny`, `huge` | `SyncedSizeMultiplier`, a SyncVar |
| `gravity_high`, `gravity_low` | `SyncedGravityMultiplier` |
| `slowmo`, `speedup` | `SyncedTimeScaleMultiplier` |
| spin and weight side effects | derived from the synced size on each machine |
| `break` | `PhoneDestroyObserverRpc`, per player |
| `vibrate` | `RealignVibrationStartObserverRpc`, per player |
| `freeze` | `PlayerStreamTrollMode.RequestFreezeTargetNetworked`, backed by an `IsFrozen` SyncVar |

**Everything else** — `reverse_controls`, `no_jump`, `no_air_control`, `heavy`, `light`,
`drag`, `bouncy`, `ice`, `moon_jump`, `feather`, `long_jump`, `player_collisions` — is state
on a player instance that the game does not replicate at all. Those go over the mod's own
message instead, so they need **the mod installed on every client**. See *Sending effects to
the clients*.

The freeze and vibrate paths go through the game's streamer tooling, which is gated: if troll
mode is off or your Steam id is not whitelisted, the call is refused and the effect falls back
to being local. The log says which happened.

## Sending the host's state to the clients

For the effects the game does not replicate, writing them onto the host's copy of a remote
player does nothing: in FishNet each client simulates its own Flippy and only the resulting
transform is replicated, so the owner's next tick overwrites whatever the host wrote. The host
has to tell the other clients, and their own copy of the mod applies it locally.

Two earlier designs failed and both failures shaped the one that is in there.

A **custom FishNet broadcast** could not be sent at all: FishNet generates a serializer per
broadcast type at compile time, so a type declared in the mod has none. **Riding on the game's
`SteamAuthBroadcast`** got further but died on the receiving end — Il2CppInterop cannot build a
native thunk for a delegate taking a non-blittable struct. Anything callback-shaped hits that
wall, so what is there now polls instead of registering a handler.

The carrier is `PlayerNetworked.LookDirectionSyncVar`, a `Vector3` SyncVar whose only consumer
in the game is the troll mode look debug overlay. Three floats is not much, so four kinds of
message take turns over it every 0.1s, told apart by the whole number in `x`:

| Tag in `x` | Payload in `x` | `y` | `z` | Sent by |
|---|---|---|---|---|
| `1 × 2^20` | bitmask of the effects that are on | spin fix | weight influence | host, `Shared` |
| `4 × 2^20` | same bitmask, ignored | spin fix | weight influence | host, `Personal` |
| `2 × 2^20` | 20-bit hash of a setting's key | its value | 1 when unset | host, `Shared` |
| `3 × 2^20` | — | that player's own size | reserved | everyone, `Personal` |

The session mode is the difference between the first two tags rather than a field or a synced
setting. That is deliberate: in `Personal` mode a client ignores the host's settings, so a mode
that travelled as a setting would be ignored along with them and there would be no way back.
As a tag it arrives with every state message and cannot be switched off by the very thing it
controls.

The tags matter for a second reason. A client reads this off every player it can see,
including its own, and an untouched SyncVar is `(0,0,0)` — which without a tag is a perfectly
valid message. A real look direction is a unit vector, so a number that large cannot be one
either. Everything stays inside a float32's exact integer range of 2^24.

The size message is the one thing a client sends rather than receives. Whether FishNet lets it
is down to how the game set that SyncVar's write permission up, and that cannot be read out of
the interop — so the first write is read back and checked, and a refusal gets a line in the
log. If it is refused, personal sizes still look right to their owner and simply never reach
anybody else.

It publishes **state**, not events. An apply/stop pair can be lost or coalesced, and a lost
stop leaves a client stuck with an effect forever. Publishing what is currently true is
self-healing: the next update corrects whatever was missed, and it is compared against what is
actually running rather than against the last message seen.

## Session modes

`General/LobbyMode` on the host decides how a session works. A client follows whatever the
host is in — the row is greyed out with `the host decides this` — and falls back to its own
setting five seconds after the host goes quiet.

**`Shared`** is the mod as it has always been. What the host fires reaches everyone, and the
host's settings decide how it behaves. `tiny`, `huge`, `slowmo` and `speedup` are host-only,
because the values behind them are session-wide.

**`Personal`** is everyone for themselves. Each player fires their own effects with their own
settings and nothing lands on anybody else. In this mode:

- **Size is per-player.** `tiny` and `huge` stop being host-only and only ever change the one
  player who fired them. See below.
- **Gravity is per-player**, through the local multiplier the game already has.
- **Time scale is refused**, for anyone. The clock is the one thing a session has to agree
  on — a client running its own would be rubber-banded straight back by FishNet.
- **Nothing is synced.** No effect mask, no settings: your torque, your magnitudes, your
  durations. Otherwise a `tiny` fired by two people would come out exactly the same size,
  which rather defeats the point.

Changing mode mid-session drops everything currently applied on every machine and rebuilds it
from what the new mode says. That costs one flicker and is the only way to be sure nothing is
left stranded — switching to `Personal` stops the reconciler, so anything the host had put on
a client would otherwise sit there with nobody left to take it off.

## Per-player size

The game has no way to make one player small. `SyncedSizeMultiplier` is a SyncVar for the
whole session, and `ApplySize(PlayerRef)` — the only per-player entry point there is — reads
that same number.

So `Personal` mode does it directly: each player scales their own Flippy's root transform,
which is what the game scales too, and which is why it is a real physics change and not a
visual one. Everyone else's copy of that player is scaled the same way from the size they
publish over the mod's channel, so what you see is what they are.

Remote players are only simulated on their owner's machine, so scaling them here is for what
you see and what you bump into locally. Their own physics stays theirs.

The scale is only rewritten when it has drifted, because the game rewrites it itself on
respawn and whenever its own multiplier changes, and fighting over it every frame would be
visible. Leaving `Personal` mode puts everyone back to whatever the game says they should be.

## Everything the host decides (Shared mode)

In `Shared` mode, every setting that changes how the game plays is the host's call and clients
follow: the player tuning, each effect's on/off, duration and strength, the cooldown, the
retrigger rule, challenge mode and the size side effects. A lobby therefore plays by one set of
rules rather than by each person's own copy of them. In `Personal` mode none of this applies —
everyone is on their own numbers.

Left out are the things that are nobody else's business — the key binds, the overlay size and
the key logging — because they say nothing about how the game behaves and your own choices
there should survive joining someone's lobby.

**A client's config file is never written to.** The host's values sit on top of it in memory,
and are dropped as soon as five seconds go by without hearing from a host. Writing them into
the client's own entries would look identical for a session and then quietly persist, because
the menu saves on close: join one lobby, lose your settings. In the menu the affected fields
are greyed out and read `set by the host`, and the header says `CLIENT · host's settings`.

Values are addressed by a 20-bit hash of their config key rather than by position in a list.
Position would be fragile — the spin-to-torque rows are discovered at runtime, and a host and
a client that disagreed on how many there were would write each other's values into the wrong
fields. A hash of the key means the same thing on both machines or means nothing at all, and
a key the client does not know is simply ignored. Collisions are checked for once at startup
rather than trusted.

Changing a value in the menu sends it on the next tick. Behind that, a slow sweep re-sends
everything in turn, which is what gets a client that joined late, missed a message or reloaded
the mod back in line without anyone having to notice it went wrong.

## Size side effects

Resizing already changes how Flippy spins, and that is the game's physics rather than
anything the mod adds. The size multiplier scales the player's **root transform**, so PhysX
rebuilds the inertia tensor from the scaled collider — and that tensor grows with
`mass × size²`. The same torque then buys `size²` less angular acceleration. Mass is the
other factor in the same product, which is why changing the weight moves the spin as well.

Two settings under **Size side effects** in the menu sit on top of that:

- **Spin fix** (default 1) — cancels out the spin change resizing causes on its own. 0 is
  the game untouched; 1 makes the spin rate feel the same at any size. See below.
- **Weight influence** (default 0) — mass is multiplied by the size raised to this. 3 is
  realistic volume scaling. It defaults to 0 because mass also changes how collisions feel,
  so it is opt-in.

The spin fix is a *compensation*, not an effect of its own. At **0** you get the raw game:
a tiny Flippy spins like a top and a huge one barely turns. At **1** the coupling is divided
out and the spin rate feels the same at every size. Above 1 it overshoots and reverses which
size turns faster, which is why the range stops at 1.5.

### Why spin and weight sync for free

These two do **not** live in the size effect, and that is the point. The effect only runs on
the host, so anything it did to torque and mass stopped at the host's own Flippy — clients
ended up resized but still spinning at the untouched rate.

Instead `SizeSideEffects` runs on every machine, host and client alike, and is driven by
`SyncedSizeMultiplier`. That is a SyncVar the game already replicates, so every client sees
the same number and derives the same compensation from it. Nothing has to be sent.

The one thing that has to match is the **configuration**: both sides read their own
`SpinInfluence` and `WeightInfluence`. On the defaults they agree out of the box; if you
change them, hand the same `ChaosIsHard.cfg` to everyone or the feel will differ.

It works by scaling `TorqueStrength` by `size^((2 + weight influence) × spin fix)` — the
weight influence is inside the exponent because the mass this effect sets feeds the very same
tensor. The angular velocity cap is deliberately **not** scaled: it is the top spin speed, and
moving it as well was what made an earlier version swing wildly between 0 and 1.

## Challenge mode

Turn **Challenge mode** on in the menu and effects stop expiring: they stay until you press
their key again. It is for building a run with a fixed set of handicaps — tiny, reversed and
no air control for the whole climb, say — instead of chat firing them in bursts.

Effects in the same group still replace each other, so you cannot have `tiny` and `huge` on
at once. Turning challenge mode back off does not strand anything: whatever is active gets
its normal duration counted from that moment.

## What clients see

Size, gravity and time scale are SyncVars in the game itself, so when the host changes one
every client's copy changes too. Clients running the mod watch those three values and show
what the host is doing on their own HUD, in blue with a `~`:

```
~ TINY   6.2s
```

The `~` is there because the duration is a guess: the client cannot know the host's
configured time, so it uses its own for that effect. If both sides are on the defaults it
matches; if the host shortened `tiny` to 4s, the client's bar still runs to 10s.

Effects with no synced counterpart — break, freeze, the control ones — happen only on the
host and leave nothing for a client to detect, so they are not mirrored.

## Player tuning

The `SPIN`, `JUMP` and `AIR` pages write straight into the game's `PlayerSettingsSO`, which
is where the spin speed actually lives. A value you have not touched reads `(game)` and is
left exactly as the game shipped it — nothing is written until you move it, because that
asset is shared by the whole session and guessing at a default nobody documented would
change the game for someone who never opened the menu. `Del` hands one value back, `RESET
ALL` hands the whole page back.

The effects that write to the same asset — `spin`, `ice`, `moon_jump`, `long_jump`,
`feather` — are computed from your tuned value and revert to it, so a spin effect running
out does not quietly undo the torque you set.

The rows of the spin speed to torque table are not in the mod's source: their number and
their columns are read off a live asset the first time you are in-game, and they appear on
the `SPIN` page once they have been. A row the game hands out as a copy rather than a
reference cannot be written to, and shows up greyed out as `read-only in this build` instead
of pretending to work.

The two curve-shaped settings sitting next to these — the horizontal jump demultiplier and
the air control strength by velocity — are left alone. A curve cannot be driven from a
numeric row.

## Presets

The `PRESETS` page saves named settings to `BepInEx\plugins\ChaosIsHard\Presets\`, as two
independent kinds:

- `<name>.params.json` — everything except the key binds: the player tuning, every effect's
  on/off, duration and strength, the cooldown, the size side effects.
- `<name>.binds.json` — the key binds only.

They are separate because they are shared for different reasons. A set of parameters
describes how the game should feel and travels between people; binds are personal and depend
on what your stream integration is set up to send. Loading one never touches the other.

Type a name into the field at the top and press `SAVE` (or Enter). Each row has `LOAD` and
`DELETE`; deleting asks once, turning red and reading `SURE?` for three seconds. `↑↓` picks a
row, `Enter` loads it, `Del` deletes it, `Tab` switches between the two lists.

Values are stored the same way the `.cfg` stores them, so the files stay readable and a
preset written by an older version still loads: keys it does not recognise are skipped and
anything it does not mention is left as it is. A file that will not parse is still listed, so
it can be deleted from in-game rather than leaving the list stuck.

## Settings file

Everything lives in `BepInEx\plugins\ChaosIsHard\ChaosIsHard.cfg`, next to the dll rather
than in `BepInEx\config`, so the whole mod is one folder you can copy between installs and
keep your binds. It is written when you close the menu — not only on a clean shutdown — so
an alt-F4 or a crash does not lose what you just changed.

The player tuning lives in its `[Tuning]` section, where `NaN` means "leave the game's own
value alone".

## Host only, and why

Size and time scale only exist as *synced* values on the game's `GameplayModifiersManager`.
A client can ask the server for them, but the server validates that request against a
streamer whitelist keyed on your Steam id, and the id comes from the connection rather than
from anything the client sends. So:

- **Hosting your own session (including offline): everything works**, and size, gravity and
  time scale apply to the whole lobby.
- **Joining someone else's session:** gravity still works, but only on you — it falls back
  to the local gravity multiplier, which is never validated. Size and time scale are
  rejected and the overlay tells you so.

Everything else (break, checkpoints, controls, jumping, air control) is client-side and
works either way.

Set `HostSyncMode` to `ForceRequest` if the server has actually whitelisted you. The mod
checks half a second later whether the value moved and tells you if the host refused.

## Installing

1. Install **BepInEx 6 IL2CPP** into the game.
2. Run the game once so BepInEx generates `BepInEx\interop`.
3. Drop `ChaosIsHard.dll` into `BepInEx\plugins\ChaosIsHard\`.

Config lands in `BepInEx\plugins\ChaosIsHard\ChaosIsHard.cfg` after the first run. Every
effect gets its own `[Effect.<id>]` section with `Enabled`, `Key`, `Duration` and
`Magnitude`. You can edit it by hand or from the in-game menu — they are the same values.

## Building

```
dotnet build -c Release -p:GameDir="D:\playtest\Flipping is Hard Playtest v1.8.001"
```

Add `-p:Deploy=true` to copy the dll straight into that install's plugin folder, or run
`build.bat` to do both installs at once.

The mod compiles against the interop assemblies of the game you point `GameDir` at, so the
signatures can never drift from the build it runs on. It builds clean against the **Steam
demo**, **playtest v1.8.001** and **playtest v1.7.002 Fridge**. After a game patch, delete
`BepInEx\interop`, run the game once and rebuild.

### Running on a build it was not compiled against

The demo is missing `GameManager.IsCustomizationScreenShown`, which the playtest has. A
direct call to a member the running build does not have throws `MissingMethodException` as
soon as the calling method is JITed — which is what stopped every effect on the demo, since
that flag sat on the guard path each command goes through.

Members that are not in every build therefore go through `src/GameCompat.cs`, which resolves
them by reflection once, caches the delegate, and falls back to a default when they are
absent. If a future patch adds or removes a state flag, put it there rather than calling it
directly. The rest of the API used by the mod is identical across all three builds, verified
by diffing their interop assemblies.

## Non-US keyboards

The Input System reads **physical key positions on a US layout**, not the letter printed on
the cap. That is why the defaults live on the numpad: it is layout-invariant and it is what
stream integrations send as scancodes. If a bind does not fire, set
`General.LogAllKeyPresses = true` and watch the BepInEx log to see what the game actually
receives — some tools send virtual keys instead of scancodes.

## Things worth knowing

- **Effects revert themselves** on expiry, on the panic key, when you leave to the menu and
  when the game shuts down. Triggering an effect that conflicts with an active one (two
  sizes, two gravities) reverts the first one properly before applying the second.
- **Dying mid-effect is fine.** Instance-scoped effects re-apply to the new Flippy and keep
  counting down.
- **Bouncy does not go through the physics material,** and two earlier attempts that did
  both failed. `PlayerSettingsSO` carries `NormalPhonePM`, `DestroyedPhonePM` and
  `AutoAlignSlidyMaterial`, and the game assigns `sharedMaterial` from them on state changes,
  throwing away the instance the bounciness was written to — that is the "it worked, then it
  stopped". On top of that `PlayerContactModifier` registers `OnContactModify` with PhysX and
  rewrites contact properties on every contact touching the player, after the material is
  resolved, so it has the last word regardless. The bounce is therefore applied outside the
  solver: on the frame the player lands, the velocity along the ground normal is restored to
  what a restitution of the magnitude would have produced. Nothing in the game can undo an
  explicit velocity change.
- **The shared-tuning effects carry a small risk.** `moon_jump`, `ice`, `spin`, `feather`,
  `bouncy` and `long_jump` write to `PlayerSettingsSO`, a ScriptableObject shared by the
  whole session. The mod snapshots the pristine values before touching it and restores them
  on the way out, but a hard crash mid-effect leaves the tuning changed until you restart
  the game. The snapshot goes to the log (`[SNAPSHOT]`) so it can be recovered by hand, and
  `AllowSharedAssetEffects` in the menu turns the whole group off if you would rather not.
- **Shared-tuning effects are not re-applied on respawn.** They live on the shared asset
  rather than the player instance, so unlike the others they are not re-applied to the new
  Flippy — they simply keep running on the asset until they expire.
- **Effects are not hidden from the game's own systems.** If you care about leaderboard
  times or achievements, assume a run with effects in it is not a clean run.

## Measured in-game

Three things about the game's own behaviour could not be settled by reading its assemblies,
because the IL2CPP interop carries signatures but no method bodies. The diagnostics key
(**Numpad .**) answered them:

- **The size multiplier scales the collider, not just the visual.** At `0.35` the world
  bounds went from `(0.87, 1.63, 1.80)` to `(0.28, 0.19, 0.70)`. `tiny` and `huge` are real
  physics changes — you genuinely do fit through smaller gaps.
- **The local gravity multiplier does not touch `Physics.gravity`.** It stayed at
  `(0, -9.81, 0)` while the effective multiplier went to `0.25`, so the game applies it to
  the player itself. No side effects on props or debris in the scene.
- **`IsValidMultiplier` accepts 0 to 100 and rejects negatives.** The magnitude ranges in
  the config are well inside that, so nothing gets silently dropped.

Re-run it after a game update if any of this starts behaving differently.
