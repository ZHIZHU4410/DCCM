# 胡桃夹子强化

强化胡桃夹子（`StunMace`）的三段连招。根据 `res/data.cdb` 的 `weapon` 表，原版三段圆形攻击判定的直径为 5、4、5 格，强化后为 **15、12、15 格**。原版挥锤特效也放大到三倍。

每次攻击在命中帧产生一个扩散的绿色波纹，边界使用当前连招的攻击区域。判定范围内的敌人先受到 **3 秒定身**，这一下挥锤随即触发原版定身暴击，并获得 **额外 200% 伤害**。其他来源的定身也能触发该倍率。伤害沿用游戏的武器属性、装备词缀及敌人减伤判定。

挥锤和定身波都能命中攻击范围内的隔墙敌人。武器攻速倍率为 **3×**，挥锤动画随攻击加速，命中后的收招控制锁缩短为原来的三分之一。

## 构建与安装

需要《死亡细胞》v35、DCCM 35.16.4、MDK 1.0.1 与 .NET 11 SDK。

1. 在 `StunMaceOverhaul/` 执行 `dotnet build -c Release`。 [DCCM MDK 文档](https://dead-cells-core-modding.github.io/docs/zh/docs/dev/mdk/)
2. 将 `bin/Release/net11.0/output/StunMaceOverhaul/` 整个复制到游戏的 `coremod/mods/`。 [DCCM 安装文档](https://dead-cells-core-modding.github.io/docs/zh/docs/tutorial/install-mods/)
3. 通过 DCCM 启动游戏，装备胡桃夹子。

卸载时退出游戏，再从 `coremod/mods/` 移除 `StunMaceOverhaul`。如未加载，可在 `coremod/logs/log_latest.log` 中查看 `StunMaceOverhaul` 条目。

## 游戏资源与模组引用

| 用途 | 游戏资源 | 模组引用 |
| --- | --- | --- |
| 原版攻击范围 | `res/data.cdb` 中 `weapon` 表的 `StunMace.strikeChain` | 由游戏构建 `Weapon.areas`，模组按段放大 |
| 原版挥锤特效 | `res/atlas/fxWeapon.atlas` 及 `res/atlas/fxWeapon-0.png`、`res/atlas/fxWeapon-1.png` | 放大游戏生成的 `fxHammerA`、`fxAtkBroadSwordA` 和 `fxHammerC` 实例 |
| 定身波 | 游戏的 `h2d.Graphics` | `RootWave.cs` 在运行时绘制 |

`StunMaceOverhaulMain.cs` 注册攻击、特效与伤害 Hook。 [`DCCM` Hook 文档](https://dead-cells-core-modding.github.io/docs/zh/docs/dev/hooks/)

C# 实现由 OpenAI Codex 协助编写。挥锤贴图引用游戏自带资源。

1.1.0 已通过 DCCM 35.16.4 编译，实机效果待验证。
