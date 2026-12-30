# 群消息定时助手

Windows 上的单任务定时器。默认弹出本地提醒，适合复制到个人微信。需要自动发送时，可使用企业微信群机器人 Webhook。使用发布包无需安装 Python，也无需保持微信客户端打开。

[下载 Windows 版](https://github.com/shelby1006/wechat-group-timer/releases/latest) · [使用说明](docs/使用说明.txt) · [参与开发](CONTRIBUTING.md) · [MIT 许可](LICENSE)

![用虚构的周会提醒演示正文预览和工作日调度](docs/preview.png)

## 先试一次本地提醒

1. 下载 Release 中的 `WeChatTimer-v0.1.0-Windows.zip`，核对 `SHA256SUMS.txt` 后完整解压。需要 Windows 10/11、Windows PowerShell 5.1 和 .NET Framework 4.8。
2. 双击 `Check.cmd` 做离线自检。双击 `Start.cmd`，点「5 秒试跑」。这两步都不联网。
3. 选择时间和重复方式，填入群聊备注与正文。比如「今天是{日期}，{星期}。请在 {时间} 前更新周报。」
4. 点「预览执行日期」检查未来最多五次执行时间，再点「启动提醒」。到点后按 Ctrl+C 复制正文，自己选择发送位置。

支持单次、每天、周一至周五或自选星期。周一至周五不含节假日调整。按本机时区执行，电脑需要保持唤醒，应用和控制台需要保持打开。

## 自动发送到企业微信群

在有权限的企业微信群中取得[群机器人 Webhook 地址](https://developer.work.weixin.qq.com/document/path/91770)。选择机器人模式，点击「核对并启动发送」。把地址粘贴到弹窗的专用输入框，核对群和消息，再勾选确认。地址决定目标群，备注只在本机展示。**请把地址当成密码保管**，不要放进正文、截图、日志或 Issue。

- 仅接受企业微信官方 HTTPS 群机器人文本接口。机器人模式会向企业微信提交正文，不读聊天记录，不操作个人微信。正文最多 1900 个 UTF-16 单元，机器人模式还会检查 2048 个 UTF-8 字节上限。
- 同一用户数据目录下，按机器人与计划时刻在请求前占位。关机后错过的消息不会回放，运行中迟到满 60 秒会跳过。跨设备的计划独立，各自都可能发送。
- 接口接受请求不代表群成员已收到。网络中断、返回错误或结果不明时，程序停止后续发送，不自动重试。请先核对群消息。点击「停止」无法撤回已经发出的请求。
- 只有主动加密保存才写入计划。使用 [Windows DPAPI 当前用户范围](https://learn.microsoft.com/dotnet/api/system.security.cryptography.dataprotectionscope)，同一账户运行的程序也可能读取。机器人地址仅用于本次任务，重开程序回到未启动的提醒模式。

## 开发与验证

```powershell
python build.py
pwsh -NoProfile -File ./package/WeChatTimer/WeChatTimer.ps1 -SelfTest
```

开发构建需要 Python 3.10+，仅用标准库。生成的 Windows 包在 `package/`。源码和构建脚本可以直接审阅。离线测试使用模拟机器人，Windows 加密测试使用临时目录。界面图来自 Linux 下的 Mono 模拟环境，Windows 外观可能不同。尚未进行真实群投递验收。

本项目由社区独立开发，与腾讯或微信官方无隶属关系。
