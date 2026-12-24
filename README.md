# Med Tweaks

面向 **SPT 5.0.0（兼容 Tarkov 1.3.5.1.48982）** 的独立、纯服务端医疗物品调整模组。版本 `0.2.0`，模组 GUID `com.work.medtweaks`。

启动时在内存中调整 `TemplateTable`：

- 注射器借用血包的 `MedKitComponent` 资源字段，实现 50 次使用。
- 恢复类血包按运行时当前数值重算 `HpResourceRate`，默认平均每秒恢复约等于当前最大耐久的 35%。

> **当前验证状态**：已针对本机 SPT 5.0.0 运行时 DLL 通过 `dotnet build`（主工程和测试工程均 0 警告 0 错误），并通过 11 项内存模拟测试；**尚未安装到游戏目录、尚未启动服务端、尚未进入游戏实测**。游戏内效果、SPT 5.0.0 IL2CPP 客户端的界面显示与其它模组的运行时共存情况仍需实测，详见[验证状态与未验证风险](#验证状态与未验证风险)。

## 功能

### 1. 注射器使用 50 次

扫描当前加载的内存模板，候选条件为运行时 `Properties.ItemSound == "med_stimulator"`。本机 2026-12-25 只读扫描 SPT 5.0.0 / Tarkov 1.3.5.1.48982 的模板快照中匹配 22 个物品（含 Morphine `544fb3f34bdc2d03748b456a`）；该数量只是快照，不是写死的列表。

对每个**未跳过**的候选模板：

- 设置 `MaxHpResource = injectorUses`（默认 `50`）。
- 保持/设置 `HpResourceRate = 0`。
- 不修改其它字段。

实现原理是借用血包资源字段，而不是原版注射器的 uses 字段：在旧版 4.1.6 客户端程序集中核对到，`EFT.InventoryLogic.Meds` 看到 `MaxHpResource > 0` 会创建 `MedKitComponent`；`MedEffect.Residue` 在 `HpResourceRate == 0` 时，每完成一次使用将资源减 1，扣到 `<= 0` 才移除物品，因此形成 50 次使用。**SPT 5.0.0 的客户端已换成 IL2CPP（`GameAssembly.dll` / `il2cpp_data`），这套旧版反编译机制在 5.0.0 下尚未验证，必须实机确认 50 次消耗和显示效果。**

保护规则，按优先级：

1. 模板 ID 在 `excludedItemIds` 中：状态 `excluded`，不改。
2. `injectorUses == 0`：状态 `disabled-setting`，不改。
3. 当前 `MaxHpResource == injectorUses` 且 `HpResourceRate == 0`：状态 `unchanged`（重复启动的幂等分支），不改。
4. 当前 `MaxHpResource` 或 `HpResourceRate` 任一非 0：视为用户或其它模组已定制，状态 `customized-skipped`，记录警告并保留原值，不静默覆盖。
5. 其余情况设置两个目标字段，并回读验证；读回不一致记 `failed`。

`0.2.0` **没有强制覆盖开关**：已有非 0 值的注射器只会 `customized-skipped`。之前是否被其它模组改过取决于运行时快照，不能假设是原版值。已存在 `MaxHpResource == injectorUses && HpResourceRate == 0` 的注射器第二次启动会记 `unchanged`，日志和报告仍会写明目标值与当前值。

**潜在副作用**：这是借用血包字段，客户端可能把它当血包资源显示（例如 `50/50` 或资源条）。Morphine 的 `StimulatorBuffs` 为空，加组件后的适用性、能否正常使用以及使用体验都**必须实机验证**。

### 2. 血包恢复速度

只处理同时满足以下条件的恢复类血包：

- 运行时 `ItemSound == "med_medkit"`；
- 模板沿 `Parent` 祖先链属于 MedKit 基类 `5448f39d4bdc2d0a728b4568`；
- 当前 `MaxHpResource > 0`；
- 当前 `HpResourceRate` 是有限正数。

这里额外做了**祖先校验**，原因来自本机 5.0.0 模板的真实数据：只读扫描到 12 个 `ItemSound == "med_medkit"` 的模板，其中 7 个是 MedKit 基类下的恢复类血包；另外 3 个手术包、1 个注射器盒和 1 个新增疫苗盒 `6acc4ab371e6deed2d0e5afa` 也使用同一个 `ItemSound`（后两者的 hp 字段为空）。尤其 Sanitar 手术包 `5e99735686f7744bfc4af32c` 的新快照是 `MaxHpResource=3000`、`HpResourceRate=1`、`MedUseTime=16`，如果只按 `ItemSound` 和正数判断就会被误算成 0.35 × 3000 × 16 = 16800。用 MedKit 基类祖先过滤后，只调整 7 个恢复类血包，不碰手术包、注射器盒、疫苗盒或其它恰好使用 `med_medkit` 的模板。

公式（所有输入都取运行时当前值）：

```text
HpResourceRate = medkitHealFractionPerSecond × 当前 MaxHpResource × 当前 MedUseTime
```

- `hpResourceRate` 是**一个完整使用周期的总恢复量**，不是每秒量。旧版客户端反编译中的 `hpResourceRate / medUseTime` 才约等于平均每秒恢复量（5.0.0 客户端行为待实测）。
- 因此默认系数 `0.35` 表示平均每秒恢复约当前最大耐久的 **35%**；改成 `0.45` 就是约 45%。系数只允许在 `0~1`，`0` 表示不调整血包。
- 只写 `HpResourceRate`；`MaxHpResource`、`MedUseTime`、`BodyPartTimeMults`、`Buffs`、`Effects` 等其它字段全部保持运行时原样。
- 如果 `MaxHpResource <= 0`、当前 `HpResourceRate` 非正/非有限数、`MedUseTime <= 0` 或非有限数、或算出的目标值非有限/非正数，跳过并记 `invalid-skipped` 警告。
- 因为公式**必然重算** `HpResourceRate`，手动改过某个血包 `HpResourceRate` 的特调值会被覆盖；如要保留特调，把该物品 ID 放进 `excludedItemIds`。被排除的血包不会被公式检查或修改，状态为 `excluded`，日志明确写出“formula not applied”。
- 重复启动时若当前 `HpResourceRate` 已等于公式目标值，记 `unchanged` 并回读比较；不会因为重复运行累乘。

本机 2026-12-25 的 **SPT 5.0.0 / Tarkov 1.3.5.1.48982** 只读模板快照（**仅用于理解当前默认效果，不作为程序输入**；其它模组或用户改过后运行时值可能不同）：

| 物品 | 模板 ID | 当前 MaxHpResource | 当前 MedUseTime | 当前 HpResourceRate | 0.35 下目标 HpResourceRate | 约平均 HP/秒 |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| AFAK | `60098ad7c2240c0fe85c570a` | 400 | 3 | 60 | 420 | 140 |
| IFAK | `590c678286f77426c9660122` | 300 | 3 | 50 | 315 | 105 |
| Salewa | `544fb45d4bdc2dee738b4568` | 400 | 3 | 85 | 420 | 140 |
| Grizzly | `590c657e86f77412b013051d` | 1800 | 5 | 175 | 3150 | 630 |
| 普通 Medkit | `5755356824597772cb798962` | 100 | 2 | 50 | 70 | 35 |
| Automedkit | `590c661e86f7741e566b646a` | 220 | 3 | 70 | 231 | 77 |
| Sanitar IFAK | `5e99711486f7744bfc4af328` | 3000 | 2 | 1 | 2100 | 1050 |

**Grizzly 等大耐久血包会非常快**：快照下 Grizzly 每个 5 秒周期恢复 3150，平均 630 HP/秒；Sanitar IFAK 也会达到 1050 HP/秒。这很可能明显改变游戏平衡和体验，请按需调低系数或排除对应物品。旧版客户端实际使用时对每个部位的 `WorkStateTime` 可能还会受 `BodyPartTimeMults` 影响，因此“平均 HP/秒”是近似值，5.0.0 下需游戏内实测。

### 3. 配置

启动时读取一次，优先读取 DLL 同目录的 **`config.jsonc`**，不存在时回退 **`config.json`**：

- 两者都存在：警告并使用 `config.jsonc`。
- 两者都缺失：使用内置默认配置并警告。
- 配置读取失败、JSON 语法非法或根不是对象：使用全部内置默认并警告。
- 非法字段值逐字段回退默认并警告；未知字段警告并忽略（方便未来扩展）。
- JSONC 支持 `//`、`/* */` 注释和尾逗号，使用 `System.Text.Json` 的 `JsonDocumentOptions` 实现，**没有引入新 NuGet 包**。
- 键名大小写不敏感；字段名不区分大小写时仍会检测重复键并警告。

| 字段 | 类型 | 默认 | 有效范围/规则 | 说明 |
| --- | --- | --- | --- | --- |
| `enabled` | bool | `true` | 仅 `true`/`false` | `false` 时不修改模板，不写应用报告（旧 `report.json` 不会被删除）。 |
| `injectorUses` | 整数 | `50` | `0~999`；必须是 JSON 整数 | 注射器目标次数；`0` 不调整注射器。非法回退 `50`。 |
| `medkitHealFractionPerSecond` | 数值 | `0.35` | `0~1` 且有限 | 血包恢复系数；`0` 不调整血包。非法回退 `0.35`。 |
| `excludedItemIds` | 字符串数组 | `[]` | 每项非空字符串 | 两类调整都始终跳过；未知 ID 警告但不崩溃；数组里任一元素非法时整个数组回退 `[]` 并警告；重复项去重。 |
| `writeReport` | bool | `true` | 仅 `true`/`false` | 启动应用后是否写 DLL 同目录的 `report.json`。`false` 时修改照常生效。 |

其它字段暂不加入配置，保持精简。`enabled: false` 时不会修改模板也不会写应用报告；若目录中已有以前生成的 `report.json`，本模组**不删除也不改写**它，请以本次日志为准。`writeReport: false` 时模板修改仍会生效，日志仍包含 before/after，但不会写报告文件。

#### report.json 与日志

`writeReport: true` 且 `enabled: true` 时，每次启动应用后向 DLL 同目录写 `report.json`（只写这份报告，绝不写回任何游戏数据库）：

- 顶层：`generatedAt`、`mod`、`version`、`status`（`ok` / `disabled` / `completed-with-errors`）、`configSource`、生效的 `config`、`configWarnings`、`warnings`、`summary`、`items`。
- 每个进入调整流程的目标模板一条记录：`id`、`name`（优先短名，否则全名，否则 ID）、`fullName`、`category`（`injector` 或 `medkit`）、`status`、`reason`、`before`、`after`。`before`/`after` 记录本模组关心的 `maxHpResource`、`hpResourceRate`、`medUseTime`；其它模板属性不写入报告，仅由测试哨兵验证保持不变。
- `summary` 含总数、应用/未变/定制跳过/排除/设置禁用/无效跳过/失败计数、未命中恢复类候选数 `nonRecoveryMedkitsIgnored`、缺失排除项数、警告数，以及按 `injectors`、`medkits` 分类的计数。
- 状态：`applied`（已改并回读一致）、`unchanged`（已是目标值）、`customized-skipped`（注射器已有非 0 值）、`excluded`、`disabled-setting`（对应配置为 0）、`invalid-skipped`（运行时数值无效）、`failed`（读取/写入/回读异常）。
- 报告写入失败只记录警告，不使模组或服务端崩溃。日志均以 `[MedTweaks]` 开头，每个实际调整目标会打印 before → after；`customized-skipped`、非法输入、缺失排除 ID 等会以 Warning 打印。日志还会在启用时打印一次“PostLoad 单次执行、last writer wins、未安装 OnUpdate 守护”的共存提醒。

配置默认示例见 [config.jsonc](config.jsonc)。

## 运行环境、加载顺序与共存风险（SPT 5.0.0）

2026-12-25 对当前 SPT 5.0.0 安装目录做了**只读核对**（未修改游戏目录，未启动服务端，未执行任何模组代码）：

- 新的 `SPT_Runtime` 下目前没有 `user\mods` 目录（旧安装位置 `user\mods\MedTweaks` 也不存在）；尚无已安装的服务端模组，也没有可检查的 profile。
- `BepInEx\plugins` 目前只有 `sptushonka`；游戏根目录是 IL2CPP 布局（`GameAssembly.dll`、`EscapeFromTarkov_Data\il2cpp_data`），已不存在旧版的 `Managed\Assembly-CSharp.dll`。
- 因此 0.1.0 文档中关于 SVM、WTT-ContentBackport、acidphantasm-progressivebotsystem、AmandsSense 等旧环境的扫描结论**不再适用于当前运行时**。以后安装其它模组时，需要重新检查它们是否会改写 `TemplateTable` 字段或在客户端读取/覆盖相关资源字段。

**静态检查或依赖注入顺序不等于运行时无冲突。** MedTweaks 注册为 `[Injectable(InjectionType.Singleton, OnLoadOrder.PostLoad)]` 的 `IOnLoad`，仅执行一次。SPT 5.0.0 将 `TypePriority < 200000` 与 `>= 200000` 的 `IOnLoad` 分开调用；`OnLoadOrder.PostLoad`（`1000000`）属于后者，由 `SPTStartupHostedService` 在加载 bundles 后调用，仍在服务就绪前。其它模组若在 MedTweaks **之后**加载，或在 `OnUpdate` / 其它回调里继续写 `MaxHpResource`、`HpResourceRate`、`MedUseTime`、`ItemSound`，最终值会由最后一次写入者决定（**last writer wins**）。`report.json` 与日志只是 MedTweaks 执行那一刻的快照，不代表之后没有被覆盖，也不证明此时模板表已完全可供客户端使用。

`0.2.0` **故意不使用 `IOnUpdate` 守护或循环重写去“抢值”**。如果发现共存冲突：

1. 查看日志和 `report.json`，确认 MedTweaks 是否执行以及其它模组的加载顺序；
2. 用 `excludedItemIds` 保护不想让本模组改的物品，或临时只启用其中一个模组定位冲突；
3. 不要默认加 Update 守护来覆盖其它模组；需要兼容时应明确读取并尊重对方结果后再设计。

## 安装与回滚

> 游戏目录在本次开发中始终只读。安装、启动服务端以及进游戏验证均需另行明确授权，本次**没有**安装或启动服务端。

计划安装位置（手动获得授权后）：

```text
E:\Escape From Takov\SPT_Runtime\user\mods\MedTweaks\
  MedTweaks.dll
  config.jsonc
  package.json
  README.md
  README.en.md
  LICENSE
```

- 把 `bin\Release` 下的 `MedTweaks.dll` 与该目录的说明/配置/`package.json` 复制到 `user\mods\MedTweaks`；不要复制 SPT 的服务端 DLL（csproj 的引用已 `Private=false`，不会复制）。
- 如需自定义配置，修改模组目录里的 `config.jsonc`（或改放一个 `config.json`）。启动时只读取一次，改配置后需重启服务端。
- 重启服务端后，让客户端重新进入新局/重新获取模板，才能验证服务端模板改动在客户端生效。是否需要“重新开局”而不是仅重启，取决于客户端缓存行为，**未实测**。
- 游戏数据库 `items.json` 不会被本模组打开写入或修改；本模组只改 `TemplateTable` 内存并写 `report.json`。

### 回滚

1. 停止服务端（需要明确授权才可启动/停止）。
2. 删除或移走整个 `user\mods\MedTweaks` 目录（至少移除 `MedTweaks.dll`），重启服务端即可撤销本模组的内存调整；或者只把 `config.jsonc`/`config.json` 的 `enabled` 设为 `false` 并重启（不会改模板，也不会写新报告），并把 `injectorUses`、`medkitHealFractionPerSecond` 设为 `0` 可分别单独停用两项调整。
3. 因为不写游戏数据库，回滚不需要还原 `items.json`。如果其它模组在磁盘上本来就有自己的覆盖，移除本模组后仍由它们决定结果。

## 验证状态与未验证风险

### 已完成（本地，未启动服务端）

- `dotnet build MedTweaks.csproj -c Release -p:SptDir="E:/Escape From Takov/SPT_Runtime"`：针对本机 SPT 5.0.0 运行时 DLL 编译，**0 警告 0 错误**（本机 .NET SDK 11.0.100-preview 编译 `net10.0`，预览 SDK 的 NETSDK1057 是信息消息，不是编译警告）。
- 内存模拟测试 `dotnet build tests/MedTweaks.Tests.csproj -c Release` 与 `dotnet run --project tests/MedTweaks.Tests.csproj -c Release --no-build`：**11/11 通过，0 警告 0 错误**。覆盖：
  - 仓库内 `config.jsonc` 真实文件可解析（含注释）；
  - JSONC `//`、`/* */` 注释与尾逗号、`config.json` 回退、`config.jsonc` 优先；
  - 默认 50 次 / `HpResourceRate=0`、默认 0.35 公式、手术包与注射器盒守卫、日志/报告 before-after；
  - SPT 5.0.0 快照用例：22 个运行时注射器全部设为 50/0；7 个恢复类血包按 5.0.0 当前值算出 420/315/420/3150/70/231/2100；3 个手术包（含 Sanitar `3000/1/16` 陷阱）、旧注射器盒和新增疫苗盒 `med_medkit` 均被忽略且保持不变；
  - 自定义运行时 `MaxHpResource`/`MedUseTime` 的公式使用当前值、0.45 系数、重复应用幂等（`unchanged`）；
  - `excludedItemIds` 跳过、缺失 ID 警告、未排除的手动 `HpResourceRate` 被重算；
  - 非法配置逐字段回退默认并警告（含非法 JSON、非对象根、错误类型/范围）；
  - 缺失/异常模板跳过不崩溃（无效 `MedUseTime`、非有限数、零耐久、祖先环、属性读取抛错）；
  - `injectorUses=0` 或 `medkitHealFractionPerSecond=0` 分别不调整对应类别；
  - `writeReport=false` 不写报告但仍应用；`enabled=false` 不修改模板也不写应用报告；
  - 其它模板属性使用哨兵值验证未变；重复运行无副作用。
- 测试不启动服务端，也不读取或写入真实 `items.json`；测试临时文件只写 `tests/bin/Release` 下的工作目录并在结束后清理。
- 对构建出的 `bin\Release\MedTweaks.dll` 做只读元数据反射核对：`ModGuid=com.work.medtweaks`、`Name=Med Tweaks`、`Version=0.2.0`、`SptVersion=~5.0.0`，`Injectable.InjectionType=Singleton`、`TypePriority=1000000`，`IOnLoad=True`、`IOnUpdate=False`（方法为 `OnLoadAsync(CancellationToken)`）。

### 未验证（必须实机确认）

以下均**未在本机游戏内实测**，因为本轮未获授权安装到 `E:\Escape From Takov\SPT_Runtime\user\mods\MedTweaks` 或启动服务端：

- 真实 DI 是否按预期向 `MedTweaksMod` 注入同一个 `TemplateTable`；SPT 5.0.0 在 `SPTStartupHostedService` 中调用 `OnLoadOrder.PostLoad` 时模板表与后续流程是否已就绪，以及相对其它模组的实际执行顺序。
- SPT 5.0.0 客户端已改为 IL2CPP：旧版 4.1.6 关于 `Meds`、`MedKitComponent`、`MedEffect.Residue` 的反编译结论尚未在 5.0.0 下重新验证，注射器 50 次实现机制与 UI 显示均需实机确认。
- 注射器是否真的消耗 50 次后移除；每次使用后资源是否正好减 1；客户端是否显示 `50/50`、资源条、可堆叠/检查界面等副作用。
- **Morphine** 是否可正常使用、是否作用于合理身体部位、是否会得到 Buff、是否有经验或使用时长异常（其 `StimulatorBuffs` 为空，客户端行为需实测）。
- 血包默认 0.35 的实际恢复速度、是否受游戏生命上限影响、是否过于迅速；`BodyPartTimeMults` 对实际 `WorkStateTime` 的影响；Grizzly 等大血包的实际体验。
- **旧库存物品**（已拥有、放在仓库/背包/安全箱中、装备在快捷栏的注射器和血包）是否立即或重新取得模板后生效；重连、重新开局后的模板刷新行为。
- **中断使用**（移动、被攻击、取消读条、死亡等）后的资源扣除、剩余次数与移除时机；是否会出现无限使用或提前消失。
- 重启服务端后的幂等状态、重新开局后的持久化表现；后续安装的其它服务端模板模组是否在 MedTweaks 之后覆盖字段，以及客户端插件是否影响显示。
- `report.json` 在真实模组目录的写入权限与中文 UTF-8 显示；日志格式在 SPT 实际日志中的呈现。
- 其它未列出的边界：与其它修改 `MedUseTime`/`ItemSound` 的模组同时运行、配置字段误写后的回退行为等。

**已知风险提示**：本模组借用血包字段会改变客户端对物品的组件判断，可能带来 UI 或使用逻辑副作用；0.35 会让 Grizzly 等大血包恢复极快；手改过 `HpResourceRate` 的血包若未加入 `excludedItemIds` 会被公式重算；其它模组可能 last-writer-wins 覆盖本模组结果；`enabled: false` 不删旧 `report.json`，不要误把旧报告当成本次运行结果。

## 开发与测试

```powershell
# 构建主工程（SPT 路径可覆盖 SptDir）
dotnet build MedTweaks.csproj -c Release -p:SptDir="E:/Escape From Takov/SPT_Runtime"

# 构建并运行纯内存测试（不引用 SPT DLL，不启动服务端）
dotnet build tests/MedTweaks.Tests.csproj -c Release
dotnet run --project tests/MedTweaks.Tests.csproj -c Release --no-build
```

目录结构：

```text
MedTweaks.csproj          主工程（引用 SPT 服务端 DLL，Private=false）
Mod.cs                    DI 注入、IModMetadata、TemplateTable 只读适配器、日志适配器
Config.cs                 配置默认值、JSONC 解析、回退与校验
MedTweaksCore.cs          纯核心引擎、报告 DTO、日志/模板抽象
config.jsonc              带完整注释的默认配置示例
package.json              SPT 模组包元数据
README.md / README.en.md  中文 / 英文文档
LICENSE                   MIT
tests/                    无 SPT 依赖的内存模拟测试
.gitignore                忽略 bin/、obj/、report.json、COMMIT_MSG.txt
.gitattributes
```

实现边界：

- 仅服务端，交付物中**没有 BepInEx 客户端 DLL**。
- 只读 `TemplateTable.Items[itemId].Properties`，只写 `MaxHpResource` 与 `HpResourceRate` 这两个目标字段；不写任何磁盘 `items.json` 或其它数据库文件。`report.json` 是唯一可选写出的运行时文件。
- 接口抽象确保引擎只能通过 setter 写这两个字段；模拟测试用额外属性哨兵验证其它字段保持不变。

## 许可

[MIT](LICENSE) © 2026 WS-CatGirl（路边一只萝莉控芙芙）

English documentation: [README.en.md](README.en.md)
