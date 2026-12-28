# 轻记

轻记是一个半透明的 Windows 桌面待办小窗。可以快速记录任务、填写中文截止日期和详情，拖动待办和分类调整顺序。勾选后会先显示删除线，3 秒内可以取消，随后自动归档。

## 从源码运行

在 Windows 上安装 .NET 9 SDK 和 Microsoft Edge WebView2 运行时。在项目目录打开 PowerShell，执行以下命令。

```powershell
dotnet publish Todo.csproj -c Release -o .\轻记
& .\轻记\轻记.exe
```

首次构建需要联网从 NuGet 下载依赖。具体操作见[使用说明](使用说明.txt)。

## 数据与同步

待办保存在程序目录下的 `数据/tasks.json`，上一次保存的副本为 `tasks.json.bak`。这些文件不纳入 Git 版本管理，请另行备份。

手机同步需要电脑端保持运行。仅在可信的局域网中开启同步，手机扫码后即可访问。连接使用明文 HTTP，持有链接的人可以读写待办。关闭同步或退出程序后，原链接失效。
