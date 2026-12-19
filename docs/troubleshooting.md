# 故障排查

## 打印后没有出纸

1. 查看日志：`C:\ProgramData\R330InkBridge\bridge.log`
2. 确认服务状态：`Get-Service R330InkBridge`
3. 确认日志里有“已转发”记录。

常见日志含义：

| 日志 | 含义 | 处理 |
|---|---|---|
| `已转发` | 转换并发送成功 | 检查实体打印机状态 |
| `没有找到 R330 ESC i 光栅墨道` | 数据不是该驱动的 RAW 输出 | 确认虚拟队列使用 `EPSON R330 Series` 驱动 |
| `无法安全解析的 ESC i 墨道` | 遇到未知格式 | 记录当时的质量/纸张设置，任务不会转发 |
| `安全校验失败` | 输出仍含坏通道 | 不应出现，请提交 issue 并附日志 |
| `暂时无法领取捕获文件` | 文件仍被占用 | 通常会自动重试 |

## 任务卡在 failed 目录

`C:\ProgramData\R330InkBridge\jobs\failed` 中保存的是**未转发**的数据，可直接删除。

需要定位原因时，可用：

```powershell
& "C:\Program Files\R330InkBridge\R330InkBridge.exe" planes "失败文件.input.prn"
```

## 颜色不对

1. 先确认没有直接选 `打印机坏 不要选`。
2. 确认 `calibration.ini` 数值是否符合预期。
3. 用内置测试页验证：

```powershell
& "C:\Program Files\R330InkBridge\R330InkBridge.exe" test-print "Epson R330 CMYK Bridge"
```

4. 检查驱动中的纸张类型是否与实际纸张一致。

## 重装驱动后失效

重装驱动可能删除或重建实体队列。重新运行 `Install.bat` 即可，脚本会自动重新识别并重命名实体队列、更新服务参数。

## 服务启动失败

```powershell
Get-EventLog -LogName System -Source "Service Control Manager" -Newest 20
```

如果程序路径变化，重新运行 `Install.bat` 会重写服务配置。

## 升级程序

1. 用新版本 `R330InkBridge.exe` 覆盖安装目录下的同名文件前，先停服务：

```powershell
Stop-Service R330InkBridge -Force
```

2. 建议直接重新运行 `Install.bat`，脚本会处理停服务、复制、重启。

## 卸载

```powershell
Stop-Service R330InkBridge -Force
sc.exe delete R330InkBridge
Remove-Printer -Name "Epson R330 CMYK Bridge"
Remove-Item "$env:ProgramFiles\R330InkBridge" -Recurse -Force
Remove-Item "$env:ProgramData\R330InkBridge" -Recurse -Force
```

卸载后如需恢复原厂使用，把实体队列 `打印机坏 不要选` 改回原名称，并恢复墨盒位置。
