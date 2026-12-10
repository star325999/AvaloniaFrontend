# AutomationSystem Avalonia 前端

这是当前工作区内 WinForms 工程的独立前端复现。项目使用 .NET 10、Avalonia 11.3 和 Fluent 主题，启动入口为 `Program.cs`。主工程与本项目分别构建。

## 启动

在 `AvaloniaFrontend` 目录执行：

```powershell
dotnet run --project AvaloniaFrontend.csproj
```

生成带运行时的 Windows x64 版本：

```powershell
dotnet publish AvaloniaFrontend.csproj -c Release -r win-x64 --self-contained true -o bin/Release/net10.0/win-x64/publish-docking
```

执行 `bin/Release/net10.0/win-x64/publish-docking/AvaloniaFrontend.exe` 启动发布版。

## 原项目界面对应关系

| 原项目来源 | Avalonia 界面 |
| --- | --- |
| `AutomationSystem/SystemMainForm.*`、`AutomationSystem/DockPanel` | 主菜单、快捷工具栏、文档标签、错误列表、状态栏，含相机与图像显示窗口。按需求省略主界面左侧流程列表、右侧工具箱及其视图入口。 |
| `UIControl/UIControl.HalconVision` | 数据输入与输出查看。 |
| `Halcon/Halcon.DetectionTree` | 默认打开六面板检测工作区，含检测树、图像、属性/算法、参数、阈值、结果。另有旧版检测树配方编辑器。 |
| `Halcon` 下的标定及工具窗体 | 手动标定、自动标定、坐标输入及旧工具参数。`Preview/LegacyForms.json` 保存从 WinForms Designer 提取的界面配置。 |

## 交互范围

窗口切换、可见性、参数编辑、树节点操作、图片查看和缩放由 Avalonia 实现。相机、标定计算、检测执行、工程或配方读写使用本地预览状态。工程和配方的文件对话框保留选择与确认步骤。扩展菜单的三项通讯设置沿用原项目的预留入口。

主窗口与检测工作区分别支持拖放停靠。拖动窗口标签或面板标题时，停靠指示会显示放置位置。拖到中央可合并成标签页，拖到四向指示可左右或上下分栏，拖到停靠区域外可浮动。浮动窗口可以拖回停靠区域，分栏大小可通过拖动分隔线调整。

点击窗口或面板的 × 后，可从主窗口的「视图」或检测工作区的「面板」菜单重新打开。图钉可将工具面板收起到边缘，左右侧边标签的中文逐字竖排。悬停或点击标签可临时展开，再点图钉可恢复固定显示。按 `Esc` 或点击工作区其他位置可收起临时展开的面板。布局在当前运行会话中有效。

可在检测工作区用 `Ctrl+O` 选择导入文件、`Ctrl+S` 选择导出位置、`Ctrl+I` 选择图片和 `F5` 触发预检界面反馈。
