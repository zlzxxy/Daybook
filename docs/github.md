# 将笔记备份到自己的 GitHub 私有仓库

只在本机写笔记时，可以跳过整页设置。拾日不会使用项目作者的 GitHub 登录，也不会把笔记传到项目源码仓库。

## 首次连接

1. 在自己的个人账号下[新建仓库](https://github.com/new)，例如 `my-notes`。选择 **Private**，添加 README 以初始化默认分支。建议单独使用一个仓库存放笔记。
2. 在 GitHub 的[细粒度访问令牌设置](https://github.com/settings/personal-access-tokens)中创建令牌。资源所有者选择自己的账号，设置合适的有效期，仓库范围选 **Only select repositories**，只勾选刚才的私有仓库。仓库权限中为 **Contents** 选择 **Read and write**。
3. 打开拾日左下角 **存储与导出**，填入 `你的用户名/my-notes` 和令牌，点击 **验证并连接**。此时只向 GitHub 验证身份和仓库信息，不上传笔记。
4. 若勾选了记住连接，拾日会用当前 Windows 用户的 DPAPI 保护连接信息，并保存至 `%LOCALAPPDATA%\Daybook\connection.dat`。默认不勾选，退出程序后需要重新连接。请勿将令牌放在笔记、截图或问题反馈中。

GitHub 官方参考包括[管理个人访问令牌](https://docs.github.com/en/authentication/keeping-your-account-and-data-secure/managing-your-personal-access-tokens)和[仓库文件读写权限](https://docs.github.com/en/rest/repos/contents)。

## 每天如何提交

选择日期，写完后点 **提交当天**。输入框里尚未保存的最后一条也会一起保存并提交。单次提交最多更新一份文件，如 `daily/2026/06/2026-06-01.md`。GitHub 会保留提交时间和历史版本。

- 本地添加、修改、删除、切换日期、关闭或重启程序都不会自动上传。
- 联网失败时，本机记录仍保留。网络恢复后再次点 **提交当天**。上传内容与远端相同时不会重复写入。
- 删除最后一条后，需要再次确认才会删除 GitHub 当前版本中的文件。历史版本可能仍包含原文。
- 遇到远端冲突时，先保存两份副本并比较内容。拾日不会擅自覆盖被其他设备修改的同名文件，也不会自动从远端拉取。

在 **存储与导出** 点击 **断开并忘记连接** 可移除程序保存的授权信息，笔记留在本机。若令牌泄露或不再使用，请在 GitHub 设置中将它撤销。使用私有仓库时也应检查协作者和仓库的访问权限。
