"""在临时目录复现 NetLib 边界问题；不修改生产代码。"""

from pathlib import Path
import subprocess
import tempfile
from xml.sax.saxutils import escape

change_dir = Path(__file__).resolve().parent
repo_root = change_dir.parent.parent
project_reference = escape(str(repo_root / "Old8Lang.NetLib/Old8Lang.NetLib.csproj"))

with tempfile.TemporaryDirectory(prefix="old8-quality-probe-") as scratch:
    scratch_dir = Path(scratch)
    project = scratch_dir / "QualityProbe.csproj"
    project.write_text(
        '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'
        '<OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework>'
        '<Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>'
        '</PropertyGroup><ItemGroup>'
        f'<ProjectReference Include="{project_reference}" />'
        '</ItemGroup></Project>',
        encoding="utf-8",
    )
    (scratch_dir / "Program.cs").write_text(
        (change_dir / "quality-probe.cs.txt").read_text(encoding="utf-8"),
        encoding="utf-8",
    )
    result = subprocess.run(
        ["dotnet", "run", "--project", str(project), "-v:quiet"],
        cwd=repo_root,
        timeout=90,
        check=False,
    )
    raise SystemExit(result.returncode)
