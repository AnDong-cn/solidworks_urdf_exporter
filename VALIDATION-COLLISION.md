# 附加干涉模型验证记录（2026-12-10）

- 功能提交：`cbb4a91`；分支：`codex/export-collision-models`。
- 基线：本机已安装的 `1.6.1-16-g37ac0b0-step.1`（DLL SHA256 `40A529DE14513EE44DBCCE31D3C90F4E06E5124282F7BF9847ABFDD9C8E95635`）。
- 验证环境：Windows x64、SolidWorks 2025 SP0.0、VS2022、.NET Framework 4.8；Release x64。
- 新插件版本：`1.6.1-19-gcbb4a91-step-collision.1`。

## 构建与测试

Release 构建、测试和 Inno Setup 安装包编译全部成功。

| 检查 | 结果 |
| --- | --- |
| 原 STEP 集成与更新前版本回归 | 13 项通过，0 失败、0 跳过 |
| 新增附加干涉模型测试 | 9 项通过，0 失败、0 跳过 |
| STA 界面选择、link 切换、移除、清空与失效项保留 | 已通过，包含在上述 9 项中 |
| 原 STL、STEP、URDF、CSV 和质量/惯量回归 | 已通过 |
| 安装版 0/1/2 个附加模型的完整导出及坐标检查 | 3 项通过，0 失败、0 跳过 |

新增测试覆盖：选择 0/1/2 个项目；单独 Body；隐藏的子装配体；重复零件实例；多实体合并；平移和旋转的 link 坐标系；配置保存重开和中文实体名称；旧配置空列表；克隆与 CSV 合并保留；3DXML/不导出 mesh/参考 frame 跳过；目标 STL 被占用时保留旧文件；失效项不改变后续编号；其他项目继续导出；临时文件清理；主 STL 名称冲突保护；导出后的活动文档、设置与隐藏状态恢复。

非对称验证模型的子装配体项目含 4 个盒体，生成 48 个三角形；单独 Body 项生成 12 个三角形。逐角点双向比较确认没有混入其他模型，最大误差分别约 `2.55×10⁻⁸ m` 和 `1.61×10⁻⁸ m`，低于要求的 `10⁻⁵ m`。

原有三个仓库示例与更新前 DLL 比较，STL 三角形排序后数值差为 0；URDF/CSV 的结构和文本保持，数值通过原有 `10⁻¹⁰×max(1, |原值|)` 比较。原 STEP 重新导入检查通过；STEP 内部编号与时间戳变化不作为几何差异。

## 安装包与备份

本机安装程序退出码为 0，64 位 COM 注册成功。已从 SolidWorks 获取插件对象，实际加载路径为 `C:\Program Files\SolidWorks Corp\SolidWorks\URDFExporter\SW2URDF.dll`；安装后的 DLL 与下列经过测试的 Release DLL 哈希一致。

安装包：`artifacts/installer/sw2urdfSetup-step-collision.exe`。

```text
安装包 SHA256
4838AF36C6BFE7E27CA9CC6E3DC1050903030109A9EC95A72F246C6D36D4345D

已测试的 Release DLL SHA256
92091DD494DCCB4ECA1E826528DB1BCEF028822AD5A8821C435B6FE3BEA58EE8
```

更新前插件的 42 个文件及相关注册信息已备份到 `artifacts/backup/20261210-082021`，每个文件核对 SHA256。关闭 SolidWorks 后，可在管理员 PowerShell 执行备份目录内的 `Restore-InstalledPlugin.ps1` 回滚。

完整测试日志：`artifacts/collision-release-validation.log`。安装日志为 `artifacts/collision-plugin-install.log`，安装后验证为 `artifacts/installed-collision-validation.log`。包含两个附加 STL 的安装版示例包保存在 `artifacts/installed-collision-example/collision_test`。这些本机二进制与日志不提交到源码仓库。

安装后检查同时运行了 SolidWorks 插件与外部测试进程，原始日志存在上游 log4net 共用日志文件的争用信息；3 项几何/输出检查全部通过，单进程的 22 项 Release 测试已验证故障日志和集中提示。
