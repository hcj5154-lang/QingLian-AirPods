# 轻连 · QingLian AirPods

在 Windows 11 上配对 AirPods Pro 3。第一次使用时，轻连会标出充电盒的双击位置。配对后，可以直接从系统托盘重新连接耳机，并查看声音是否已切到耳机。

**[下载 Windows x64 免安装版](https://github.com/hcj5154-lang/QingLian-AirPods/releases/download/v1.0.0/QingLian-AirPods.exe)** · [31 秒操作演示](https://github.com/hcj5154-lang/QingLian-AirPods/releases/download/v1.0.0/QingLian-Demo.mp4) · [版本说明和校验文件](https://github.com/hcj5154-lang/QingLian-AirPods/releases/tag/v1.0.0)

<p align="center">
  <img src="docs/pairing.png" width="315" alt="轻连首次配对页，蓝圈标出充电盒正面的双击位置">
  &nbsp;
  <img src="docs/devices.png" width="315" alt="已配对的耳机列表，可查看输出状态或重新连接">
</p>

## 第一次配对

1. 开启电脑蓝牙，双击下载的 `QingLian-AirPods.exe`。无需安装或管理员权限。
2. 将两只耳机放回盒中，开盖并靠近电脑。**轻点两下充电盒正面，等白灯闪烁**。
3. 保持开盖，点「搜索附近的耳机」。确认自己的耳机名称，点「配对」，按 Windows 的提示操作。
4. 配对后戴上耳机，等 Windows 准备好音频。看到「已连接 · 默认输出」即可播放。

如果曾经给耳机改名，请找改过的名称。界面截图和演示视频均使用示例设备，实际名称可能不同。

## 日常重连

戴上耳机，打开轻连，在「已配对的耳机」里点「连接」。点右上角的减号可把窗口收进系统托盘，右键单击蓝色耳机图标可选择「连接常用耳机」。点窗口的关闭按钮会退出轻连，已有的蓝牙连接会保留。

| 遇到的问题 | 可以尝试的操作 |
| --- | --- |
| 开盖后仍然搜不到 | 确认白灯正在闪烁。常规搜索约 30 秒，也可以点「换用兼容搜索」，约 10 秒后会列出附近的经典蓝牙设备。 |
| 电脑离耳机很近仍然搜不到 | 检查台式机无线天线是否接好。打开 Windows 蓝牙设置，在「添加设备」中查看全部设备，或在支持的系统上把「蓝牙设备发现」改为「高级」。 |
| 已配对但无法重连 | 如果耳机正在连接手机，可先从手机断开，再在轻连中重试。驱动不支持快捷重连时，可从 Windows 蓝牙设置连接。 |
| 显示已连接，声音仍从扬声器传出 | 如果状态是「非默认输出」，点「声音」，在 Windows 声音设置里选耳机。轻连不会自行更改默认输出。 |

## 兼容性与隐私

- 面向 Windows 11 x64 和经典蓝牙音频，配对图示针对 AirPods Pro 3。其他型号进入配对模式的方法可能不同。
- 程序使用 Windows 蓝牙和音频接口。普通启动只检查本机蓝牙状态和配对记录，点击搜索后才查找附近设备。只有用户选择设备才发起配对。
- 不上传设备信息，不修改驱动，不设置开机启动。常用耳机的设备容器标识保存在 `%LOCALAPPDATA%\QingLianAirPods\device.txt`。退出后删除程序和偏好文件即可移除轻连，Windows 的配对记录会保留。
- 发布的 EXE 未做代码签名。可在下载目录运行 `Get-FileHash .\QingLian-AirPods.exe -Algorithm SHA256`，与发布页的 `SHA256SUMS.txt` 对照。

## 从源码构建

使用 64 位 Windows 11 自带的 .NET Framework 4.8、WPF、C# 编译器和 Windows 元数据。无需安装 Visual Studio 或下载 NuGet 包。在项目根目录的 PowerShell 中运行以下命令。

```powershell
.\build.ps1
.\QingLian.exe
```

构建输出为 `QingLian.exe`。如需在首次启动进程时直接搜索，可运行 `.\QingLian.exe --scan`。

### 测试

```powershell
.\build.ps1 -Test
.\Test.exe
```

测试程序读取本机蓝牙状态和音频端点，用模拟设备验证界面与匹配逻辑，并在当前目录生成预览图。可选的 `.\Test.exe scan` 还会执行两轮实际搜索，不会配对或连接设备。

### 实现和参考

- [Pairing.cs](Pairing.cs) 使用 Windows 设备发现与[系统配对接口](https://learn.microsoft.com/en-us/windows/apps/develop/devices-sensors/pair-devices)。[Classic.cs](Classic.cs) 提供[经典蓝牙查询](https://learn.microsoft.com/en-us/windows/win32/api/bluetoothapis/nf-bluetoothapis-bluetoothfindfirstdevice)。
- [Audio.cs](Audio.cs) 通过设备容器匹配音频端点，向音频驱动发送[重连请求](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/ksproperty-oneshot-reconnect)。[Flow.cs](Flow.cs) 会再次检查播放端点的实际状态。重连思路可参考 [ToothTray](https://github.com/m2jean/ToothTray)。
- [Apple 官方配对说明](https://support.apple.com/zh-cn/guide/airpods/dev499c9718b/web) · [微软蓝牙问题排查](https://support.microsoft.com/zh-cn/windows/hardware/bluetooth/fix-bluetooth-problems-in-windows)

轻连是独立开发的 Windows 工具，与 Apple 无隶属关系。
