# Agent notes — Jellyfin.Plugin.PhoenixAdult fork

Read this before touching the fork. Content moved out of Alma's global MEMORY.md on 2026-12-01, text unchanged.

## 上游边界

- Jellyfin.Plugin.PhoenixAdult（fork gythialy/Jellyfin.Plugin.PhoenixAdult）：所有改动只提交 PR 到自己的 fork（origin/master），一律不要向上游 DirtyRacer1337/Jellyfin.Plugin.PhoenixAdult 发 PR（用户 2026-10-30 明确要求，永久有效）。Jellyfin 运行时/.NET 共享框架自带的库（Microsoft.Extensions.* 等）不要通过 dependabot 升级（用户 2026-11-28 明确）：ILRepack 不合入这些 DLL，发布包只有插件 DLL，升到服务器框架没有的版本会导致运行时加载失败；已在 `.github/dependabot.yml` 加 ignore（工作区改动，待提交）。

## 目标服务器版本

- Jellyfin 服务器（ubuntu 主机上的 jellyfin 容器）始终跑最新正式版：当前 ABI 为 12.4（插件 targetAbi 12.0.0.0 仍可加载）。排查/适配 web 客户端相关问题一律按最新正式版来 —— 10.11 起 web 是 React 重写版（#reactRoot + hash 路由 #/details?id=…），旧的 jQuery DOM 类名（.actionSheet/.btnMoreCommands/#itemDetailPage）已不存在。
