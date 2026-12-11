# 本机环境约定

- Python 一律用 `uv run python ...`（本机无 `python3`/`py` 在 PATH 上；`uv 0.13.6` 已验证，`uv run python --version` 可用）。
- 测试：`dotnet test avalonia-reactor/AvaloniaReactor.slnx --nologo`（在仓库根目录执行；跑前先关掉可能占用 DLL 的 Reactor.Demo 进程）。
