# Med Tweaks

A standalone, **server-only** medical-item tweak mod for **SPT 5.0.0 (compatible Tarkov 1.3.5.1.48982)**. Version `0.2.0`, mod GUID `com.work.medtweaks`.

At server startup it adjusts the in-memory `TemplateTable`:

- Injectors borrow the health-kit `MedKitComponent` resource fields to provide 50 uses.
- Recovery medkits have `HpResourceRate` recalculated from their current runtime values, defaulting to an average heal of about 35% of current maximum durability per second.

> **Verification status**: builds against the local SPT 5.0.0 runtime DLLs pass with 0 warnings and 0 errors (both main and test projects), and all 11 in-memory tests pass. **The mod has not been installed into the game directory, the server has not been started, and nothing has been tested in-game yet.** In-game behaviour, SPT 5.0.0 IL2CPP client UI display and runtime compatibility with other mods still require real testing; see [Verification status and untested risks](#verification-status-and-untested-risks).

## Features

### 1. Injectors get 50 uses

The mod scans the loaded in-memory templates. Candidates are runtime `Properties.ItemSound == "med_stimulator"`. A read-only scan of the local SPT 5.0.0 / Tarkov 1.3.5.1.48982 template snapshot on 2026-12-25 matched 22 items (including Morphine `544fb3f34bdc2d03748b456a`). That count is a snapshot only, not a hard-coded list.

For every candidate that is **not skipped**:

- Set `MaxHpResource = injectorUses` (default `50`).
- Keep/set `HpResourceRate = 0`.
- Touch no other fields.

This borrows the health-kit resource fields; it is not a native injector uses field. In the old 4.1.6 client assembly, `EFT.InventoryLogic.Meds` creates a `MedKitComponent` when it sees `MaxHpResource > 0`. With `HpResourceRate == 0`, `MedEffect.Residue` subtracts 1 from `HpResource` after each completed use and only removes the item when the resource reaches `<= 0`, which produces 50 uses. **SPT 5.0.0 uses an IL2CPP client (`GameAssembly.dll` / `il2cpp_data`) instead; this old decompiled mechanism has not been verified on 5.0.0, and both 50-use consumption and UI display must be tested in-game.**

Protection rules, in order:

1. Template ID is in `excludedItemIds`: status `excluded`, unchanged.
2. `injectorUses == 0`: status `disabled-setting`, unchanged.
3. Current `MaxHpResource == injectorUses` and `HpResourceRate == 0`: status `unchanged` (idempotent repeated-startup branch), unchanged.
4. Either current `MaxHpResource` or `HpResourceRate` is non-zero: treat the injector as already customised by the user or another mod; status `customized-skipped`, log a warning, keep the existing values and never silently overwrite them.
5. Otherwise set both target fields and read them back; a read-back mismatch is recorded as `failed`.

`0.2.0` has **no force-override switch**: injectors with existing non-zero values are only `customized-skipped`. Whether another mod changed a value can only be known from the runtime snapshot; do not assume it is a vanilla value. On a second startup an injector that already has `MaxHpResource == injectorUses && HpResourceRate == 0` is recorded as `unchanged`; the log and report still show the target and current values.

**Possible side effects**: because these are borrowed health-kit fields, the client may present injectors as health resources (for example `50/50` or a resource bar). Morphine has an empty `StimulatorBuffs` list, so whether it remains applicable, usable and how it feels with the added component **must be tested in-game**.

### 2. Medkit healing speed

A template is treated as a recovery medkit only when all of these are true:

- Runtime `ItemSound == "med_medkit"`.
- Its `Parent` ancestry reaches the MedKit base `5448f39d4bdc2d0a728b4568`.
- Current `MaxHpResource > 0`.
- Current `HpResourceRate` is a finite positive number.

The extra **ancestry check** comes from real local 5.0.0 data. A read-only scan found 12 templates with `ItemSound == "med_medkit"`: 7 are recovery medkits under the MedKit base, while 3 surgical kits, 1 injector case and 1 new vaccine case `6acc4ab371e6deed2d0e5afa` share the same sound (the latter two have no HP fields). In particular, the Sanitar surgical kit `5e99735686f7744bfc4af32c` is `MaxHpResource=3000`, `HpResourceRate=1`, `MedUseTime=16` in the snapshot; using only the sound and positive-value checks would wrongly compute 0.35 × 3000 × 16 = 16800. The MedKit-base ancestry guard limits changes to the 7 recovery medkits and leaves surgical kits, injector cases, vaccine cases and other templates that merely use `med_medkit` untouched.

Formula (all inputs are read from the current runtime template):

```text
HpResourceRate = medkitHealFractionPerSecond × current MaxHpResource × current MedUseTime
```

- `hpResourceRate` is **total HP restored per full use cycle**, not HP per second. In the old client, only `hpResourceRate / medUseTime` approximates average healing per second (5.0.0 behaviour needs in-game verification).
- Therefore the default factor `0.35` means an average of about **35% of current maximum durability per second**; `0.45` means about 45%. The factor is restricted to `0~1`, and `0` disables medkit adjustment.
- Only `HpResourceRate` is written. `MaxHpResource`, `MedUseTime`, `BodyPartTimeMults`, `Buffs`, `Effects` and every other field keep their runtime values.
- If `MaxHpResource <= 0`, current `HpResourceRate` is non-positive/non-finite, `MedUseTime <= 0` or non-finite, or the computed target is non-finite/non-positive, the item is skipped with an `invalid-skipped` warning.
- The formula **always recomputes** `HpResourceRate`, so a hand-tuned value will be overwritten unless the item ID is placed in `excludedItemIds`. Excluded medkits are not validated or changed by the formula; they get status `excluded`, and the log explicitly says “formula not applied”.
- On a repeated startup, if the current `HpResourceRate` already equals the formula target, the item is `unchanged`; repeated runs never compound the calculation.

Local **SPT 5.0.0 / Tarkov 1.3.5.1.48982** read-only template snapshot from 2026-12-25 (**for understanding the current default effect only; never used as program input**; runtime values may differ after other mods or user edits):

| Item | Template ID | Current MaxHpResource | Current MedUseTime | Current HpResourceRate | Target HpResourceRate at 0.35 | Approx. HP/s |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| AFAK | `60098ad7c2240c0fe85c570a` | 400 | 3 | 60 | 420 | 140 |
| IFAK | `590c678286f77426c9660122` | 300 | 3 | 50 | 315 | 105 |
| Salewa | `544fb45d4bdc2dee738b4568` | 400 | 3 | 85 | 420 | 140 |
| Grizzly | `590c657e86f77412b013051d` | 1800 | 5 | 175 | 3150 | 630 |
| Standard Medkit | `5755356824597772cb798962` | 100 | 2 | 50 | 70 | 35 |
| Automedkit | `590c661e86f7741e566b646a` | 220 | 3 | 70 | 231 | 77 |
| Sanitar IFAK | `5e99711486f7744bfc4af328` | 3000 | 2 | 1 | 2100 | 1050 |

**Large-durability medkits such as Grizzly heal extremely fast.** In this snapshot Grizzly restores 3150 per 5-second cycle, about 630 HP/s, and Sanitar IFAK reaches 1050 HP/s. This can change balance and feel drastically; lower the factor or exclude individual items as needed. In the old client, `WorkStateTime` for a body part may also be affected by `BodyPartTimeMults`, so the HP/s column is approximate and must be tested in-game on 5.0.0.

### 3. Configuration

Configuration is read once at startup. The mod looks for **`config.jsonc`** next to the DLL first and falls back to **`config.json`**:

- Both exist: log a warning and use `config.jsonc`.
- Both missing: use built-in defaults and log a warning.
- Read failure, invalid JSON syntax, or a non-object root: use all built-in defaults and log a warning.
- Invalid field values fall back to their defaults per field with a warning; unknown fields warn and are ignored for forward compatibility.
- JSONC supports `//` and `/* */` comments and trailing commas through `System.Text.Json`'s `JsonDocumentOptions`, with **no new NuGet package**.
- Property names are case-insensitive; duplicate names that differ only by case are detected and warned about.

| Field | Type | Default | Valid range/rules | Meaning |
| --- | --- | --- | --- | --- |
| `enabled` | bool | `true` | Only `true`/`false` | `false` modifies no template and writes no apply report (an old `report.json` is not deleted). |
| `injectorUses` | integer | `50` | `0~999`; must be a JSON integer | Target injector uses; `0` disables injector adjustment. Invalid falls back to `50`. |
| `medkitHealFractionPerSecond` | number | `0.35` | `0~1` and finite | Medkit healing factor; `0` disables medkit adjustment. Invalid falls back to `0.35`. |
| `excludedItemIds` | string array | `[]` | Each entry a non-empty string | Always skipped for both tweaks; unknown IDs warn without crashing; if any element is invalid the whole array falls back to `[]` with a warning; duplicates are removed. |
| `writeReport` | bool | `true` | Only `true`/`false` | Whether to write `report.json` next to the DLL after startup apply. When `false`, template changes still apply. |

No extra fields are added in 0.2.0; configuration stays lean. With `enabled: false`, no template is changed and no apply report is written. If an older `report.json` exists in the directory, this mod **neither modifies nor deletes it**; trust the current log instead. With `writeReport: false`, template changes and before/after log lines still apply but no report file is written.

#### report.json and logging

When `writeReport: true` and `enabled: true`, the mod writes `report.json` next to the DLL after each startup apply (this report is the only file written, and no game database is ever written):

- Top-level: `generatedAt`, `mod`, `version`, `status` (`ok` / `disabled` / `completed-with-errors`), `configSource`, effective `config`, `configWarnings`, `warnings`, `summary`, `items`.
- One entry for every target template that reaches an adjustment path: `id`, `name` (short name, otherwise full name, otherwise ID), `fullName`, `category` (`injector` or `medkit`), `status`, `reason`, `before`, `after`. `before`/`after` hold the fields this mod cares about (`maxHpResource`, `hpResourceRate`, `medUseTime`); other template properties are not copied into the report—the tests verify they stay unchanged using sentinel fields.
- `summary` has total counts (applied, unchanged, customised-skipped, excluded, disabled-by-setting, invalid-skipped, failed), non-recovery ignored count `nonRecoveryMedkitsIgnored`, missing excluded IDs and warnings, plus per-category counts for `injectors` and `medkits`.
- Statuses: `applied` (changed and read back consistently), `unchanged` (already at target), `customized-skipped` (injector already has a non-zero value), `excluded`, `disabled-setting` (the corresponding setting is 0), `invalid-skipped` (invalid runtime values), `failed` (read/write/read-back error).
- A failed report write only logs a warning and never crashes the mod or server. Log lines start with `[MedTweaks]`; each actual target adjustment logs before → after. `customized-skipped`, invalid input and missing excluded IDs log Warning. When enabled, the log also emits one coexistence reminder: single PostLoad pass, last writer wins, no OnUpdate guard.

See [config.jsonc](config.jsonc) for the fully commented default example.

## Runtime environment, load order and coexistence risks (SPT 5.0.0)

On 2026-12-25 we performed a **read-only check** of the current SPT 5.0.0 installation (no game files were modified, no server was started, and no mod code was executed):

- The new `SPT_Runtime` currently has no `user\mods` directory (the old `user\mods\MedTweaks` install is also absent): there are no installed server mods and no profile to inspect.
- `BepInEx\plugins` currently contains only `sptushonka`. The game root uses an IL2CPP layout (`GameAssembly.dll`, `EscapeFromTarkov_Data\il2cpp_data`); the old `Managed\Assembly-CSharp.dll` no longer exists.
- Therefore the old-environment 0.1.0 findings about SVM, WTT-ContentBackport, acidphantasm-progressivebotsystem, AmandsSense and others **no longer describe this runtime**. If other mods are installed later, re-check whether they modify `TemplateTable` fields or read/override related resource fields on the client.

**Static checks or DI ordering are not a guarantee of runtime compatibility.** MedTweaks registers as a single `[Injectable(InjectionType.Singleton, OnLoadOrder.PostLoad)]` `IOnLoad`. SPT 5.0.0 invokes `IOnLoad` services with `TypePriority < 200000` and `>= 200000` separately; `OnLoadOrder.PostLoad` (`1000000`) belongs to the latter group and is called by `SPTStartupHostedService` after bundles load, still before the server is ready. If another mod loads **after** MedTweaks or keeps writing `MaxHpResource`, `HpResourceRate`, `MedUseTime` or `ItemSound` in `OnUpdate` or other callbacks, the final value belongs to the last writer (**last writer wins**). `report.json` and the log are only snapshots at MedTweaks's execution time, not proof of the final state or that the template table is ready for the client at that point.

`0.2.0` **deliberately uses no `IOnUpdate` guard and does not fight others by repeatedly rewriting values**. If a conflict is found:

1. Check the log and `report.json` to see whether MedTweaks ran and determine the other mod's load order.
2. Add the items you want to protect to `excludedItemIds`, or temporarily enable only one of the conflicting mods to isolate the cause.
3. Do not add an Update guard to overwrite other mods by default; if compatibility is needed, read and respect the other mod's result explicitly before designing a solution.

## Installation and rollback

> The game directory was read-only throughout development. Installing, starting the server and in-game verification all require separate explicit authorisation; this work **did not** install the mod or start the server.

Planned install location (manual, only after explicit permission):

```text
E:\Escape From Takov\SPT_Runtime\user\mods\MedTweaks\
  MedTweaks.dll
  config.jsonc
  package.json
  README.md
  README.en.md
  LICENSE
```

- Copy `MedTweaks.dll` and the documentation/configuration/`package.json` from `bin\Release` into `user\mods\MedTweaks`. Do not copy SPT server DLLs (the project references them with `Private=false`, so they are not copied into the output).
- To customise, edit `config.jsonc` in the mod directory (or place a `config.json` instead). It is read once at startup, so restart the server after changing it.
- After restarting the server, let the client enter a new raid / re-acquire templates before judging whether template changes reach the client. Whether a new raid (rather than only a restart) is required for client cache refresh is **untested**.
- The mod never opens or writes `items.json` or any other game database; it changes only the in-memory `TemplateTable` and writes `report.json`.

### Rollback

1. Stop the server (starting/stopping it requires explicit permission).
2. Delete or move the entire `user\mods\MedTweaks` directory (or at least remove `MedTweaks.dll`) and restart the server to revert the in-memory changes. Alternatively set `enabled` to `false` in `config.jsonc`/`config.json` and restart (no template changes and no new report); set `injectorUses` and `medkitHealFractionPerSecond` to `0` to disable the two adjustments separately.
3. Since no game database is written, rollback needs no `items.json` restoration. If other mods already apply their own disk overrides, they still determine the result after this mod is removed.

## Verification status and untested risks

### Completed locally (without starting the server)

- `dotnet build MedTweaks.csproj -c Release -p:SptDir="E:/Escape From Takov/SPT_Runtime"`: builds against the local SPT 5.0.0 runtime DLLs, **0 warnings, 0 errors** (the local .NET SDK 11.0.100-preview builds `net10.0`; its NETSDK1057 preview notice is a message, not a compiler warning).
- In-memory tests with `dotnet build tests/MedTweaks.Tests.csproj -c Release` and `dotnet run --project tests/MedTweaks.Tests.csproj -c Release --no-build`: **11/11 passed, 0 warnings 0 errors**. Coverage:
  - the repository's actual `config.jsonc` parses with comments;
  - JSONC `//` and `/* */` comments and trailing commas, `config.json` fallback, `config.jsonc` precedence;
  - default 50 uses / `HpResourceRate=0`, the default 0.35 formula, surgical-kit and injector-case guard, before/after log and report;
  - SPT 5.0.0 snapshot cases: all 22 runtime injectors become 50/0; the seven recovery medkits compute 420/315/420/3150/70/231/2100 from current 5.0.0 values; three surgical kits (including the Sanitar `3000/1/16` trap), the old injector case and the new vaccine case using `med_medkit` are ignored and left unchanged;
  - custom runtime `MaxHpResource`/`MedUseTime` used in the formula, a 0.45 factor, repeated-run idempotence (`unchanged`);
  - `excludedItemIds` skip, missing-ID warning, and recomputation of a non-excluded hand-edited `HpResourceRate`;
  - invalid configuration falling back per field with warnings (including invalid JSON, non-object roots and wrong types/ranges);
  - missing/abnormal templates skipped without crashing (invalid `MedUseTime`, non-finite numbers, zero durability, ancestry cycles, throwing property getter);
  - `injectorUses=0` and `medkitHealFractionPerSecond=0` disabling their respective categories;
  - `writeReport=false` writing no report while still applying changes, and `enabled=false` changing nothing and writing no apply report;
  - sentinel values verifying other template properties remain unchanged, plus repeated runs causing no further side effects.
- Tests do not start a server and never read or write the real `items.json`; their temporary files live only in a work directory under `tests/bin/Release` and are removed afterwards.
- Read-only reflection on the built `bin\Release\MedTweaks.dll` confirmed `ModGuid=com.work.medtweaks`, `Name=Med Tweaks`, `Version=0.2.0`, `SptVersion=~5.0.0`, `Injectable.InjectionType=Singleton`, `Injectable.TypePriority=1000000`, `IOnLoad=True`, `IOnUpdate=False` (method `OnLoadAsync(CancellationToken)`).

### Not yet verified (must be tested in-game)

None of the following has been tested in the local game client, because installation into `E:\Escape From Takov\SPT_Runtime\user\mods\MedTweaks` and server startup were not authorised for this round:

- Whether real DI injects the same `TemplateTable` expected by `MedTweaksMod`; whether SPT 5.0.0's `SPTStartupHostedService` call to `OnLoadOrder.PostLoad` finds the template table and subsequent pipeline ready; and the actual order relative to other mods.
- The SPT 5.0.0 client is IL2CPP: the old 4.1.6 decompilation findings for `Meds`, `MedKitComponent` and `MedEffect.Residue` have not been re-verified on 5.0.0; both the 50-use mechanism and UI display need in-game confirmation.
- Whether injectors really run out after 50 uses; whether the resource decreases by exactly 1 per use; client side effects such as showing `50/50`, a resource bar or inspect/stack UI.
- **Morphine**: whether it remains usable, applies to a sensible body part, grants buffs, or behaves oddly in use duration/experience (its `StimulatorBuffs` is empty; client behaviour needs testing).
- Actual medkit healing speed at the default 0.35, interaction with the health cap, whether healing is overpowered, the effect of `BodyPartTimeMults` on actual `WorkStateTime`, and real experience with large kits such as Grizzly.
- **Existing inventory items** (injectors/medkits already owned in stash, backpack, secure container or quick-access slots): whether changes apply immediately or only after re-acquiring templates; template refresh on reconnect or new raid.
- **Interrupted use** (moving, being attacked, cancelling the progress bar, dying): resource deduction, remaining uses and removal timing; possibility of unlimited uses or early disappearance.
- Idempotent state after a server restart and persistence across new raids; whether server mods installed later overwrite fields after MedTweaks, and whether client plugins affect display.
- `report.json` write permissions and Chinese UTF-8 display in the real mod directory; log presentation in SPT's actual log.
- Other unlisted edges, including running alongside other mods that change `MedUseTime`/`ItemSound` and fallback behaviour after config mistakes.

**Known risk summary**: borrowing health-kit fields changes the client's component decisions and may cause UI or usage side effects; 0.35 makes large kits such as Grizzly extremely fast; a hand-tuned `HpResourceRate` is recomputed unless excluded in `excludedItemIds`; other mods may overwrite results by last-writer-wins; `enabled: false` leaves an old `report.json` in place, so do not mistake it for this run's output.

## Development and tests

```powershell
# Build the main project (SptDir can be overridden)
dotnet build MedTweaks.csproj -c Release -p:SptDir="E:/Escape From Takov/SPT_Runtime"

# Build and run pure in-memory tests (no SPT DLL reference, no server start)
dotnet build tests/MedTweaks.Tests.csproj -c Release
dotnet run --project tests/MedTweaks.Tests.csproj -c Release --no-build
```

Layout:

```text
MedTweaks.csproj          main project (references SPT server DLLs with Private=false)
Mod.cs                    DI injection, IModMetadata, TemplateTable read-only adapter, log adapter
Config.cs                 config defaults, JSONC parsing, fallback and validation
MedTweaksCore.cs          pure core engine, report DTOs, template/log abstractions
config.jsonc              fully commented default example
package.json              SPT mod package metadata
README.md / README.en.md  Chinese / English documentation
LICENSE                   MIT
tests/                    in-memory simulated tests with no SPT dependency
.gitignore                ignores bin/, obj/, report.json, COMMIT_MSG.txt
.gitattributes
```

Implementation boundaries:

- Server-only: the deliverables contain **no BepInEx client DLL**.
- Reads `TemplateTable.Items[itemId].Properties` in memory only and writes only the two target fields `MaxHpResource` and `HpResourceRate`; never writes any on-disk `items.json` or other database. `report.json` is the only optional runtime file written.
- The interface abstraction only exposes setters for those two fields; simulated tests verify other fields stay unchanged using sentinel properties.

## License

[MIT](LICENSE) © 2026 WS-CatGirl (路边一只萝莉控芙芙)

中文文档：[README.md](README.md)
