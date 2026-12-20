# 在 VS Code 中提交并推送

本项目本地主分支固定为 `main`，配置了两个 GitHub 远程仓库：

| 远程名称 | 仓库 | 远程分支 |
| --- | --- | --- |
| `origin` | https://github.com/Advancedwarroom/aw-1-3 | `main` |
| `aw1-3` | https://github.com/Advancedwarroom/AW1-3 | `MM` |

## VS Code 日常操作

1. 打开“源代码管理”面板，检查更改。
2. 暂存需要提交的文件，填写提交信息并提交。
3. 点击“推送”会推送到默认远程 `origin/main`。
4. 要同步第二个仓库，在 VS Code 终端执行 `git push aw1-3`。仓库已配置自动映射：本地 `main` → 远程 `MM`。

## 命令行同步两个仓库

```bash
git add -A
git commit -m "填写本次修改说明"
git push origin main
git push aw1-3
```

查看配置和状态：

```bash
git status
git remote -v
git config --get-all remote.aw1-3.push
```

首次推送时，如果 Git Credential Manager 弹出 GitHub 登录窗口，使用有这两个仓库写权限的账号授权。不要使用 `git push --force` 覆盖远程历史。
