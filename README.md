# DualRoute · 双网分流助手 · 内外网免切换助手 · 内外网分流助手无需切换网络

[![下载 DualRoute.exe](https://img.shields.io/badge/Download-DualRoute.exe-087F68?style=for-the-badge)](https://github.com/Kang-linsh/DualRoute-/releases/download/v1.2.0/DualRoute.exe)
[![版本 v1.2.0](https://img.shields.io/badge/release-v1.2.0-355284)](https://github.com/Kang-linsh/DualRoute-/releases/tag/v1.2.0)
![Windows 10/11 x64](https://img.shields.io/badge/Windows-10%2F11%20x64-0078D4)
[![MIT](https://img.shields.io/badge/license-MIT-555555)](LICENSE)

**[直接下载 Windows 版（25.5 KB）](https://github.com/Kang-linsh/DualRoute-/releases/download/v1.2.0/DualRoute.exe)** · [SHA-256 校验文件](https://github.com/Kang-linsh/DualRoute-/releases/download/v1.2.0/SHA256SUMS.txt) · [所有版本](https://github.com/Kang-linsh/DualRoute-/releases)

电脑同时连着办公网和手机时，DualRoute 让指定网站走办公网，其他普通 IPv4 流量优先走手机。切换网页时无需反复切换 Wi-Fi。

## 选择连接方式

先接通两路网络，再按下表选择模式。手机通过 USB 连接时，Windows 可能将它显示为“以太网 2”或 `Remote NDIS`。如果列表里没有手机，请确认数据线支持传输、手机已开启 USB 网络共享，然后点击“刷新网卡”。

| 模式 | 办公网 | 手机网络 |
| --- | --- | --- |
| 01 | Wi-Fi | USB 网络共享 |
| 02 | 有线以太网 | Wi-Fi 热点 |

## 使用

1. 请先确认单位允许双网接入。连接两路网络，确保手机共享的是移动数据。
2. 从本项目 Releases 获取 DualRoute.exe，或按下文自行构建。修改系统路由需要管理员权限，程序未签名。
3. 选择模式，核对网卡和网关。首次运行列表为空，粘贴网址、域名或 IPv4 地址，按回车添加。两个模式共用网站列表，分别保存网卡选择。
4. 点击“启动分流”，保持窗口运行。用新连接验证网站访问。切换网络前点击“停止并恢复”。正常关闭也会尝试清理本次创建的路由。

配置保存在本机 `%LOCALAPPDATA%\DualRouteOSS\settings.txt`，以明文记录网卡标识与主机名。请勿上传配置、真实办公网址或未脱敏的网络截图。

## 工作原理与边界

- 启动时解析域名的 IPv4 地址，为每个目标添加一条经办公网关的 /32 路由。URL 路径和端口不参与分流，共用 IP 的站点和所有应用都会受影响。地址变更后需停止并重新启动。
- 手机网关使用 0.0.0.0/1 和 128.0.0.0/1 两条临时路由，保留原有默认路由。更具体的现有路由仍优先。检测到已有 /1、目标主机路由或第三个活动默认出口时会中止。
- 每 15 秒检查网卡和路由，临时路由设置 120 秒有效期。异常退出后可等待过期，再用 `route print -4` 核对。界面状态只表示路由检查结果。
- 本工具不提供网络隔离或断线保护。掉线或停止后流量可能回退至其他网卡。IPv6、DNS、代理、VPN 和已有连接可能使用其他路径。

## 本地开发

在 Windows x64 上安装 .NET Framework 4.8，打开 PowerShell，在仓库根目录运行

```powershell
.\build.cmd
```

脚本使用系统自带的 Framework64 C# 编译器，生成 `bin\DualRoute.exe` 并执行离线测试。测试覆盖网址处理、路由规划、冲突检查、失败回滚和停止清理，通过模拟接口验证写操作，不修改真实路由。实际双网连通性需要在授权环境中另行测试。

- [程序源码](src/Main.cs)
- [管理员权限清单](src/app.manifest)
- [离线测试](tests/Tests.cs)

## 发布

推送代码或提交 PR 时，GitHub Actions 在 Windows 上编译并运行测试。推送形如 `v1.2.0` 的标签后，工作流会创建带有 EXE 和 SHA-256 校验文件的草稿 Release。确认附件和说明后再手动发布。仓库须允许 Actions 创建 Release。

## 许可证

[MIT](LICENSE)
