# 闪电风暴

强化《死亡细胞》的「闪电光束」。按住攻击键后，每 0.2 秒释放一次电弧，锁定前方范围内最近的可见敌人，可隔墙命中。射程取武器原版攻击区宽度的 1.25 倍，按 v35 的原版数据是 13.75 格。

电击使用 18 倍伤害乘数并标记暴击。命中会产生蓝白电弧和电爆，空放时电弧延伸到射程边缘或墙面。持续施法不会触发武器反噬。

## 构建与安装

使用《死亡细胞》v35、DCCM、MDK 1.0.1 和 .NET 11 SDK。[DCCM MDK 文档](https://dead-cells-core-modding.github.io/docs/docs/dev/mdk/)

1. 在 `LightningStorm/` 目录执行 `dotnet build -c Release`。
2. 将 `bin/Release/net11.0/output/LightningStorm/` 整个复制到游戏目录的 `coremod/mods/` 下。[DCCM 安装文档](https://dead-cells-core-modding.github.io/docs/zh/docs/tutorial/install-mods/)
3. 用 DCCM 启动游戏，装备「闪电光束」，按住对应的武器键施法。

卸载时，退出游戏并移除 `coremod/mods/LightningStorm/`。如果模组未加载，可查看 `coremod/logs/log_latest.log` 中的 `LightningStorm` 条目。

## 更新记录

- **1.1.3** 恢复隔墙命中。
- **1.1.2** 空放电弧延伸到射程边缘，遇实墙停在墙面。
- **1.1.1** 根据原版攻击区域计算射程，向前扩展 25%。
- **1.1.0** 放电改为按住攻击键触发，增加电弧和命中反馈。

1.1.3 已在 DCCM 35.15.1 和 35.16.2 的 MDK 下编译。本次发布未运行游戏测试。模组使用 DCCM 和游戏原版特效，C# 实现由 OpenAI Codex 协助编写。
