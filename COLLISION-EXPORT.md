# 附加干涉模型 STL 导出

适用于 SolidWorks 2025 装配体导出，保留本分支原有的每 link STEP 功能。

## 使用方法

在“工具 → Export as URDF”的 link 配置页中，先在 link 树选择目标 link，然后点击 **Additional collision models** 选择框，选择零部件实例、子装配体实例或实体 Body。可从特征树选择组件，从实体文件夹选择 Body。

**Collision STL order** 列表显示导出顺序。每个列表项生成一个文件：`meshes/<link名>_collision_1.STL`、`meshes/<link名>_collision_2.STL`，编号从 1 开始。选择两个项目就生成两个 STL；多实体零件和子装配体作为一个项目时合并为一个 STL。一个实体单独作为项目时只导出该实体。

原 **Link Components** 与附加模型选择相互独立。一个实例可以同时用于原 link 几何和附加模型；不同实例分别保留。同一附加列表不重复添加同一选择。选择子装配体和其中的一个实体时，两项分别输出，允许几何重叠。

从顺序列表选中一项后点击 **Remove selected collision model** 删除，或点击 **Clear collision models** 清空。列表按选择顺序编号；切换 link 会保存并恢复各自选择。失效项显示 `[unavailable: ...]`，保留原位置，移除前不会让后续文件重新编号。配置保存到装配体内，需正常保存 SolidWorks 文档才能跨会话保留。

附加模型仅在启用 mesh 且格式为 **STL** 时导出；3DXML、“不导出 mesh”和参考 frame 跳过。单零件导出窗口不增加该功能。附加 STL 不写入 URDF，不生成附加 STEP，也不参与原 link 的质量、惯量或关节计算。CSV 格式不变，合并 CSV 时保留装配体原有的附加模型选择。

## 坐标与失败处理

附加 STL 使用对应原 link STL **实际生效的** 输出坐标系、米制尺寸与网格精度。实现复制 CAD 实体，将组件实例变换和输出坐标变换应用到临时零件，再由 SolidWorks 原生导出。选择的隐藏模型允许导出，抑制、失效、未解析或没有几何的项目会报告失败。

每项先保存为临时文件，检查成功后才替换目标文件；目标文件被占用时保留旧文件并明确提示。一个项目失败后继续后续模型和 link，最后集中提示并写入包内 `export.log`。文件名与其他 link 的主 STL 冲突时拒绝该附加项，避免覆盖主文件。已有的多余编号文件不会自动删除，使用外部程序加载时应核对本次日志中的成功项目。

旧配置没有附加模型时按空列表处理。本次也修正了配置序列化的 UTF-8 处理，避免中文实体名称损坏；并在显示可见子项后恢复原本隐藏的子装配体。

## 编译、安装与回滚

使用 VS2022、.NET Framework 4.8 和本机 SolidWorks 2025 API；依赖版本不变，普通构建不注册 COM。

```powershell
powershell -ExecutionPolicy Bypass -File scripts\Build.ps1 -Configuration Release -Test -Installer
```

该命令运行 STEP 和附加干涉模型测试，生成 `artifacts/installer/sw2urdfSetup-step-collision.exe`。产品版本以 `-step-collision.1` 结尾。

安装前用 `scripts/Backup-InstalledPlugin.ps1` 备份现有文件和注册信息。关闭 SolidWorks 后运行安装包，接受系统 UAC 提权。回滚时关闭 SolidWorks，在管理员 PowerShell 中执行备份目录内的 `Restore-InstalledPlugin.ps1`。安装标识和插件 COM GUID 保持不变。
