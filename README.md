# 雪痕 Snowdesk

Windows 桌面飘雪、积雪、滚雪球与雪人小工具。C# / WinForms，使用系统自带的 .NET Framework 4.x。

![Icon](snowdesk-icon.png)

## 使用

下载便携版并解压，双击启动程序。右键系统托盘图标可暂停、调整雪量、清雪或退出。

按住积雪拖动可形成雪球，沿积雪滚动收集雪量。两到三颗雪球可以堆成雪人。软件最大化或全屏时隐藏相应屏幕的雪景。

## 构建

在 Windows 10/11 x64 的 PowerShell 中运行：

~~~powershell
./build.ps1
~~~

产物位于 dist/Snowdesk.exe，直接双击运行。

## 当前限制

实验性桌面效果。碰撞、窗沿遮挡、落雪和多显示器行为尚未完成全面实机验证。雪量和掉落采用简化模拟。

## 致谢

交互设计参考 Flurryveil 与 Wintermas 的桌面积雪、滚雪球和雪人功能。本仓库不包含第三方安装包、解包脚本或提取资源。

## 许可

本项目源码及自制图标采用 MIT License。
