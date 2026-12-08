# 有电没 (YouDianMei)

零依赖原生 Windows 无线外设电量托盘监控程序（基于 .NET Framework 4.x 编译为单文件可执行程序 `PeripheralBatteryTray.exe`），支持 **2.4G 键鼠** 与 **Windows 蓝牙耳机**，在任务栏托盘以**三层同心圆图标**实时显示三类外设电量
<p align="center">
  <img src="docs/preview-all.png" alt="有电没总览界面" width="380" />
  <img src="docs/preview-headphones.png" alt="耳机分类视图" width="380" />
</p>

## 支持设备

设备按类别分为 **键盘**、**鼠标**、**耳机** 三大类：

- **键盘（2.4G）— 前行者 EWEADN GS98**（`VID_3554&PID_FA09`，`UsagePage = 0xFF02`，`Usage = 0x0002`）
  - 通过 20 字节 `0x13` HID 报告定时查询接收器在线状态（`0x07`）与键盘电量（`0x4A`），并监听 `0x0A` 唤醒/休眠通知；仅在键盘无按键按下且空闲超过 400ms 时发送 `0x4A` 查询。
- **鼠标（2.4G）— 英菲克 INPHIC INX SE / IN10**
  - **INX SE**（`VID_32C2&PID_0027`，`UsagePage = 0xFF0F`，OM6239 方案）：通过 16 字节 `0x0E 0x20` HID Output Report 定时同步接收器状态并监听 32 字节 Input Report（`resp[8]` 低 7 位为电量、bit7 为充电状态，`resp[9]` bit7 为在线状态），与原厂驱动 `INPHIC 英云` 共享句柄不冲突。
  - **IN10**（`VID_1D57&PID_FA65`，`UsagePage = 0x000A`）：被动只读共享监听鼠标主动上报的 5 字节 HID Input Report（`03 <type> 40/41 <charge> <level>`），与原厂驱动 `INPHIC HUB` 完全兼容不冲突。
- **蓝牙耳机（Windows PnP 电量）**
  - 已专门适配 **水月雨 太空漫游 2 Ultra**（`Space Travel 2 Ultra`，入耳式图标）与 **漫步者 W820NB 双金标版**（`EDIFIER W820NB 双金标版`，头戴式图标）。
  - 同时兼容支持 Windows 标准蓝牙电池属性（`DEVPKEY_Bluetooth_Battery`）的常见 HFP / 音频蓝牙耳机。

## 同心圆托盘图标规则

托盘图标采用「**外环 + 内环 + 实心中心点**」三层结构，**任意已连接设备均可自由分配到外环、内环、中点或从托盘隐藏**（默认外环键盘、内环鼠标、中点耳机）：

- **外环**：键盘电量
- **内环**：鼠标电量
- **实心中心点**：耳机电量
- **统一四档电量配色**（托盘图标与弹窗卡片一致）：
  - **50%–100%**：翠绿色 (`#30D158`)
  - **20%–49%**：明黄色 (`#FFC43D`)
  - **10%–19%**：橙色 (`#FF8A3D`)
  - **0%–9%**：红色 (`#F23046`)
  - **休眠 / 未连接 / 未上报**：灰白色 (`#8E8E99`)

## 功能特性

- **极简黑岛弹窗**：`UpdateLayeredWindow` 逐像素透明抗锯齿大圆角弹窗，支持高 DPI 缩放、入场扫弧、充电脉冲流光与低电量呼吸动效。
- **分类筛选与自由槽位分配**：顶部四段胶囊选择器支持 **`全部` / `键盘` / `鼠标` / `耳机`** 切换；默认仅显示已连接设备（可在托盘右键菜单勾选「显示未连接设备」）；任意设备卡片及详情页均可直接调整到 **`外环` / `内环` / `中点` / `不显`**（移入已占用槽位时自动互换），配置自动持久化至 `config.ini`。
- **详情视图与快捷启动**：点击任意设备卡片查看大环详情与相对更新时间；底部胶囊按钮支持手动刷新及快捷打开 `INPHIC HUB` / `GS98 驱动`。
- **右键菜单与低电量提醒**：支持低电量气泡提醒（≤20%）、开机自动启动、查看调试日志 `battery_tray.log`。
- **命令行诊断模式**：运行 `PeripheralBatteryTray.exe --probe` 可输出 2.4G HID 与蓝牙 PnP 设备探测结果至 `probe.log`。

## 编译方法

需 Windows 环境及自带的 .NET Framework 4.x 编译器 `csc.exe`：

```powershell
pwsh -File .\build.ps1
```

编译后将在项目根目录生成 `PeripheralBatteryTray.exe`（单文件，零外部依赖）。

## 参考与致谢

- UI 视觉语言参考：[xiaotang-daozai](https://github.com/WANGSHUISHUI2725/xiaotang-daozai)
- EWEADN GS98 协议参考：[bakiakyol/aula-f75-hub](https://github.com/bakiakyol/aula-f75-hub)、[ZGMFX01A/Wireless-Device-Battery-Monitor](https://github.com/ZGMFX01A/Wireless-Device-Battery-Monitor)
- INPHIC IN10 协议参考：[Tan-TanZi/InphicBatteryTray](https://github.com/Tan-TanZi/InphicBatteryTray)

## License

[MIT](LICENSE)
