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
| `AutomationSystem/SystemMainForm.*`、`AutomationSystem/DockPanel` | 主菜单、快捷工具栏、文档标签、错误列表、状态栏，含设备控制与图像显示窗口。按需求省略主界面左侧流程列表、右侧工具箱及其视图入口。 |
| `UIControl/UIControl.HalconVision` | 数据输入与输出查看。 |
| `Halcon/Halcon.DetectionTree` | 从方案编辑的拼版进入六面板AI编程工作区，含检测树、图像、属性/算法、参数、阈值、结果。另有旧版检测树配方编辑器。 |
| `Halcon` 下的标定及工具窗体 | 手动标定、自动标定、坐标输入及旧工具参数。`Preview/LegacyForms.json` 保存从 WinForms Designer 提取的界面配置。 |

## 检测与方案编辑

- 启动后进入检测 Mapping。顶部可切换已保存的方案、开始、暂停、继续或停止模拟检测。图中编号对应实物位置，侧栏按检测顺序列出拼版，点击可查看整图裁片和状态。底部三盏状态灯显示模拟相机、光源和运动卡的工作状态。屏蔽位置跳过检测。
- 在 Mapping 上选择「新建方案」或「编辑方案」。在整图中拍摄或导入整图。拍摄时可在同一页调整相机、光源、XYHT 和步长，记录或返回左上角 XY、右下角 XY、H、T 四组拍摄点位。拍摄后可重拍或点「使用这张」。
- 在整图上手动画框，或输入起点和像素宽高添加拼版。规则阵列可指定行列数和框间净间距，先预览再应用。可以拖动或缩放框、逐行或蛇形排序、手动提前或延后、屏蔽或恢复检测。调整检测顺序时拼版编号保持稳定。
- 从工具栏或「视图 → AI编程」可独立打开编程工作区并载入参考图。方案内的拼版仍关联各自的程序草稿。双击拼版或选中后点「进入AI编程」。在芯片图上画 ROI 或 Mark，在检测树内添加算法、调整参数与阈值。默认共享芯片程序，可在整图中为选中的拼版复制独立程序。返回时保留整图视野和选中项。拼版、ROI 和 Mark 可按住 Ctrl 逐个点选或拖框追加选择。拖动选区内的框可整体移动，按 Delete 立即删除选中项。单选时拖动边线或角落可缩放。
- 点击「保存方案」后，检测首页使用该版本的整图、拼版布局及芯片程序。草稿和已保存版本分开，方案库在本次软件会话内有效。
- 「视图 → 设备控制」与工具栏的设备控制快捷入口可随时打开独立采集页，拍摄并保存 PNG。此页和方案拍摄共用模拟设备。检测运行或暂停时，手动设备操作锁定。

## 窗口与模拟范围

主窗口文档支持拖放停靠和浮动，关闭后可从「视图」重新打开。AI编程的六个子面板固定在工作区内，分隔线可调整大小。点击图钉可收起到边缘，点击侧边标签临时展开，按 Esc 或点击工作区其他位置收起。

当前前端使用模拟相机、运动、光源和检测结果。工程文件和旧配方文件对话框提供位置选择预览。扩展菜单的三项通讯设置沿用原项目的预留入口。
