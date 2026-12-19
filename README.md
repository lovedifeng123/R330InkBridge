# R330InkBridge

把一台六色 Epson Stylus Photo R330 改造成“四色 CMYK 打印机”的 Windows 桥接程序。

> 背景：当六色打印机的黄色、黑色喷头损坏，而浅青、浅洋红、洋红、青色喷头正常时，可以通过调换墨盒位置，把黄色、黑色墨水装进两个可用的喷头槽位。本程序在打印数据层面完成墨道重映射，使电脑仍然按正常流程打印，最终只使用四个物理可用的墨道。
>
> English summary: A Windows print bridge that remaps Epson R330 ESC/P-R raster ink channels, so a six-ink printer with two dead heads can keep working as a strict four-ink (C/M/Y/K) device.

## 目录

- [适用场景](#适用场景)
- [工作原理](#工作原理)
- [墨道映射](#墨道映射)
- [安装](#安装)
- [使用](#使用)
- [校准](#校准)
- [安全策略](#安全策略)
- [验证记录](#验证记录)
- [限制与免责声明](#限制与免责声明)
- [项目结构](#项目结构)
- [开发与构建](#开发与构建)
- [许可](#许可)

## 适用场景

仅在同时满足以下条件时使用：

1. 打印机为 **Epson Stylus Photo R330**（六色：K、C、M、Y、Lc、Lm）。
2. 原黄色、原黑色喷头损坏，其余四个喷头正常。
3. 已按下列方式调换墨盒，使物理墨道变为：

| 物理槽位（驱动通道） | 实际装入的墨水 | 喷头状态 | 程序用途 |
|---|---|---|---|
| K（原黑） | 淡青 | 坏 | 永久停用 |
| Y（原黄） | 淡洋红 | 坏 | 永久停用 |
| Lc（原淡青） | 黄色 | 好 | 输出黄色 |
| Lm（原淡洋红） | 黑色 | 好 | 输出黑色 |
| M（洋红） | 洋红 | 好 | 输出洋红 |
| C（青） | 青色 | 好 | 输出青色 |

**普通未改装的 R330 不能使用本程序**，否则颜色必然不正确。

## 工作原理

```text
应用程序
   │  GDI / XPS
   ▼
虚拟队列 Epson R330 CMYK Bridge   （端口 = 文件）
   │  爱普生官方驱动生成 ESC/P-R(ESC i) 光栅数据
   ▼
文件端口 C:\ProgramData\R330InkBridge\jobs\capture.prn
   │
   ▼
R330InkBridge 后台服务
   │  1. 解析 ESC i 光栅块
   │  2. 重映射颜色编号
   │  3. 浅色墨点转为主墨道
   │  4. 可选密度补偿
   │  5. 安全校验
   ▼
实体队列 打印机坏 不要选（USB 端口，RAW 数据）
   │
   ▼
打印机
```

关键点：**不重新排版、不重新半调**。文字、图片、纸张尺寸、分辨率仍由爱普生原驱动生成，程序只改写光栅命令中的墨道编号和墨点等级，因此输出结构与原厂打印一致。

## 墨道映射

| 原驱动墨道 | 处理方式 | 最终通道 | 实际墨水 |
|---|---|---|---|
| K（0） | 改编号 | Lm（17） | 黑色 |
| Y（4） | 改编号 | Lc（18） | 黄色 |
| Lc（18） | 改为青色墨道 | C（2） | 青色 |
| Lm（17） | 改为洋红墨道 | M（1） | 洋红 |
| C（2） | 不变 | C（2） | 青色 |
| M（1） | 不变 | M（1） | 洋红 |

由此：

- 原 K、Y 两个坏喷头永远收不到光栅命令。
- 驱动程序原本用浅青、浅洋红绘制的浅色墨点，会改用真正的青墨、洋红墨打印，避免密度丢失和偏黄。
- 输出只包含 C、M、Lc、Lm 四个通道。

### ESC i 光栅格式（实测）

```text
1B 69  <color> <compress> <bits> <nL nH> <mL mH> <payload...>
      │        │          │      │        │
      │        │          │      │        └─ 行数（喷头 90 行/带）
      │        │          │      └────────── 每行字节数
      │        │          └───────────────── 每像素位数（R330 实测为 2，可变墨点）
      │        └──────────────────────────── 1 = PackBits 压缩，0 = 原始
      └───────────────────────────────────── 颜色编号：0=K 1=M 2=C 4=Y 17=Lm 18=Lc
```

墨点等级 0～3 分别对应不喷、小点、中点、大点，实测四种等级都会出现。

## 安装

### 依赖

- 64 位 Windows 10 或更高
- .NET Framework 4.8（系统自带）
- 爱普生官方 R330 驱动（驱动名 `EPSON R330 Series`）

### 步骤

1. 安装并确认爱普生驱动可用，打印机能正常打印。
2. 解压发布包到任意目录，不要直接在压缩包内运行。
3. 双击 `Install.bat`，允许管理员授权。
4. 安装脚本会自动完成：
   - 创建虚拟队列 `Epson R330 CMYK Bridge`（端口为文件，不会直接出纸）
   - 把原 R330 队列重命名为 `打印机坏 不要选`
   - 创建并启动服务 `R330InkBridge`（开机自动运行）
   - 把虚拟队列设为默认打印机
5. 安装过程不会打印测试页。

> 如果实体队列名称不同，安装脚本会自动查找同为 `EPSON R330 Series` 驱动的队列并重命名。也可手动指定：
>
> ```powershell
> powershell -ExecutionPolicy Bypass -File .\install.ps1 -TargetPrinter "你的队列名"
> ```

## 使用

正常打印，打印机选择 **Epson R330 CMYK Bridge**（已是默认）。

不要直接选择 `打印机坏 不要选`，那会绕过墨道转换，让坏喷头收到数据。

日志：`C:\ProgramData\R330InkBridge\bridge.log`
失败任务：`C:\ProgramData\R330InkBridge\jobs\failed`

## 校准

严格四色会失去原六色的浅色墨水辅助，因此中间调可能偏淡。程序内置按通道的墨点密度补偿。

配置文件 `C:\ProgramData\R330InkBridge\calibration.ini`：

```ini
# 1.00 = 原始墨量；越小越淡，越大越浓；允许范围 0.50 ~ 1.50
cyan=1.00
magenta=1.00
yellow=1.00
black=1.00
```

修改后**下一张打印立即生效**，无需重启服务。

也可以用命令行写入：

```powershell
& "C:\Program Files\R330InkBridge\R330InkBridge.exe" gain cyan=1.05 magenta=1.05
```

补偿采用 8×8 有序抖动在 2bit 墨点等级之间过渡，避免出现色阶断层；对 1bit 光栅不生效。

注意：纯色块通常已是最大墨量（等级 3），补偿无法让其更深；补偿主要影响中间调、浅色渐变和层次。

详见 [docs/calibration.md](docs/calibration.md)。

## 安全策略

程序以“宁可不出纸，也不误用坏喷头”为原则：

1. 找不到可识别的 ESC i 光栅时，整单拒绝转发。
2. 发现无法解析的墨道命令、旧式命令或未知压缩格式时，整单拒绝转发。
3. 转换后强制校验：
   - 输出不得包含原 K、原 Y 墨道；
   - 输出 Lc 数量必须等于输入 Y 数量；
   - 输出 Lm 数量必须等于输入 K 数量。
4. 校验失败的任务保存在 `jobs\failed`，不会发送到实体队列。
5. 服务以单实例运行，同一捕获文件只允许一个处理进程。

## 验证记录

已在实际改装的 R330 上完成验证：

- 六通道输入 → 四通道输出，原 K、Y 光栅数为 0。
- 浅青/浅洋红墨点成功转为主墨道，青色、洋红密度恢复，灰阶不再偏绿。
- 实际打印 PrintTest.org CMYK 测试页，青、洋红、黄、黑均正确。
- 数据层验证：转换前后长度一致、重复转换结果稳定、未知格式被拒绝。

> 数据层验证只能证明墨道与墨量正确，最终颜色仍受纸张、墨水批次和驱动设置影响。

## 限制与免责声明

- 仅适配上述改装方案，不适用于原厂六色状态。
- 无法通过软件彻底隐藏本地打印队列；本项目通过重命名 + 默认打印机来降低误点风险。
- 打印机自身的清洗、喷嘴检查仍会驱动全部喷头，属于正常维护，无法用软件关闭。
- 严格四色会牺牲部分浅色渐变细腻度，这是原理性取舍。
- 本项目与 Seiko Epson 无关，不包含任何爱普生驱动或固件。
- 改机、使用本程序产生的硬件或耗材后果由使用者自行承担。

## 项目结构

```text
R330InkBridge/
├── README.md
├── LICENSE
├── .gitignore
├── build.ps1                构建脚本
├── install.ps1              安装 / 升级脚本
├── Install.bat              一键安装入口
├── R330InkBridge.exe        已编译程序（可选）
├── src/
│   ├── R330InkBridge.cs     入口、命令行、内置测试页
│   ├── Escp2Transformer.cs  ESC i 解析、映射、补偿、校验
│   ├── Calibration.cs       密度补偿配置
│   ├── BridgeWorker.cs      文件监听与后台服务
│   └── RawPrinter.cs        RAW 数据转发
└── docs/
    ├── design.md            设计说明
    ├── calibration.md       校准指南
    ├── troubleshooting.md   故障排查
    └── 项目记忆与安装说明.txt
```

## 开发与构建

无需 Visual Studio，使用系统自带 .NET Framework 编译器：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

也可手动编译：

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /target:exe /platform:x64 /optimize+ `
  /out:R330InkBridge.exe `
  /reference:System.dll /reference:System.Drawing.dll /reference:System.ServiceProcess.dll `
  src\*.cs
```

### 命令行

```text
R330InkBridge.exe test-print <队列名>        打印内置测试页
R330InkBridge.exe inspect <PRN文件>          查看控制序列
R330InkBridge.exe planes <PRN文件>           分析墨道、位数、墨点等级
R330InkBridge.exe remap <输入> <输出>        离线执行转换
R330InkBridge.exe gain cyan=1.05 ...         写入密度补偿
R330InkBridge.exe run [捕获文件 队列 日志]   前台调试运行
R330InkBridge.exe service [...]             作为 Windows 服务运行
```

## 许可

MIT License，见 [LICENSE](LICENSE)。
