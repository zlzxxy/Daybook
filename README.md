# 拾日 · Daybook

一本按日期整理的 Windows 电子记事本。随手记下想法，晚上再整理成当天的总结。保存笔记不需要账号，也不需要网络。

**[下载 Windows x64 免安装版](https://github.com/zlzxxy/Daybook/releases/latest/download/Daybook-win-x64.zip)**　·　[版本记录](https://github.com/zlzxxy/Daybook/releases)　·　[GitHub 私有备份指南](docs/github.md)　·　[MIT 许可](LICENSE)

![拾日主窗口，日历与四条示例笔记](docs/daybook.png)

## 开始写第一篇

1. 解压 `Daybook-win-x64.zip`，双击 `Daybook.exe`。压缩包已包含 .NET 桌面运行时，界面为简体中文。
2. 日历默认选中今天。输入内容，选择日常、学习、工作、运动或娱乐，点击 **保存笔记**。
3. 保存后会保留当前分类。例如选一次“学习”就能连续写多条学习笔记。点击其他分类即可切换。当天的笔记按添加顺序排列，只标日期。
4. 点击 **导出当天** 得到一份 Markdown 文档，或在左下角 **存储与导出** 里把全部笔记导出为 ZIP。

| 快捷键 | 操作 |
| --- | --- |
| Ctrl + Enter 或 Ctrl + S | 保存到本机 |
| Enter | 在正文中换行 |
| Ctrl + K 或 Ctrl + F | 按正文、分类或日期搜索 |
| Ctrl + T | 回到今天 |
| Esc | 关闭面板或退出编辑 |

## 数据存放在哪里

每个 Windows 用户的笔记单独保存在 `%LOCALAPPDATA%\Daybook\days`。每天一份 JSON，修改时保留上一版 `.bak` 文件。程序不会自动把笔记发到网上。笔记、本地备份和导出文件均为明文。

换电脑时，请先退出拾日，复制整个 `days` 文件夹，再将它放到新电脑相同位置。目标目录已有笔记时，请先分别备份，避免覆盖。导出的 ZIP 用于阅读和归档，应用不直接导入 ZIP。

## 可选的 GitHub 私有备份

在 **存储与导出** 连接自己的私有仓库。配置后点击 **提交当天**，当天笔记会汇总为一份 Markdown 文件，其他日期不会一并提交。支持断网后手动重试和远端版本冲突提示。当前版本提供从本机到仓库的单向备份。

![存储、导出和私有仓库设置](docs/settings.png)

## 在 Windows 上构建

开发环境使用 .NET 10 SDK 和 WPF。以下命令在仓库根目录的 PowerShell 中运行。

```powershell
dotnet run --project .\Daybook
dotnet run --project .\Checks -c Release -- .\scratch
dotnet publish .\Daybook -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o .\artifacts
```

测试使用临时目录、示例笔记和模拟 GitHub 服务，不需要真实账号。界面预览会写入 `scratch`。

项目源码采用 [MIT 许可](LICENSE)。发行包内附 .NET 运行库的许可和第三方声明。Windows 下载包未经代码签名，可在发布页核对 SHA-256。
