# 碎界破刀

强化《死亡细胞》的初始武器「生锈的刀」。挥刀时，蓝白斩击把当前地图画面切成碎片，对视野内可受击的敌人造成高额处决伤害。碎片沿刀痕分开，约半秒后淡回实时画面。

## 构建与安装

需要《死亡细胞》v35、DCCM 35.16.2、MDK 1.0.1 和 .NET 11 SDK。[DCCM MDK 文档](https://dead-cells-core-modding.github.io/docs/docs/dev/mdk/)

1. 在 `GlassExecution/` 目录执行 `dotnet build -c Release`。
2. 将 `bin/Release/net11.0/output/GlassExecution/` 整个复制到游戏目录的 `coremod/mods/` 下。[DCCM 安装文档](https://dead-cells-core-modding.github.io/docs/zh/docs/tutorial/install-mods/)
3. 用 DCCM 启动游戏，装备「生锈的刀」。在「选项 → 模组 → 碎界破刀」可设置每次挥刀 **1–8 道**斩击，默认 **3 道**。设置会保存，从下一次挥刀起生效。

卸载时，退出游戏并移除 `coremod/mods/GlassExecution/`。如果模组未加载，可查看 `coremod/logs/log_latest.log` 中的 `GlassExecution` 条目。

## 更新记录

- **1.2.0** 增加斩击次数滑条，让随机斩击覆盖更分散的屏幕区域。
- **1.1.1** 修复截图定格的问题，显式同步碎片和斩痕的渲染位置。
- **1.1.0** 采用王后刺剑风格的蓝白斩击，地图切口与刀痕对齐。

1.2.0 已使用 DCCM 35.16.2 编译，并完成覆盖全部滑条档位的切割几何检查。该版本的实机菜单和视觉表现待验证。

## 实现参考

使用 Dead Cells Core Modding。斩击视觉参考游戏中的王后刺剑，玻璃碎裂音效由游戏直接加载。C# 实现由 OpenAI Codex 协助编写。
