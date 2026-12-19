"""Run from the repository root. Never download or publish a release here."""
import ast
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import unittest
from xml.etree import ElementTree

import cv2
import yaml


def require(ok, message):
    if not ok:
        raise RuntimeError(message)


def run(*args):
    subprocess.run(args, check=True)


def check_sources():
    files = subprocess.check_output(["git", "ls-files", "-z"]).decode().strip("\0").split("\0")
    names = {}
    for name in files:
        key = name.casefold()
        require(key not in names, f"Windows path collision: {names.get(key)} / {name}")
        names[key] = name
        path = Path(name)
        require(path.is_file(), f"Missing tracked file: {name}")
        if path.suffix.lower() not in {".cs",".py",".bat",".ps1",".manifest",".json",".txt",".md",".yml",".yaml"}:
            continue
        data = path.read_text(encoding="utf-8-sig")
        require(not re.search(r"^(?:<{7}|>{7}|={7})(?: |$)", data, re.M), f"Conflict marker: {name}")
        if path.suffix == ".py":
            ast.parse(data, filename=name)
        elif path.suffix == ".json":
            json.loads(data)
        elif path.suffix == ".manifest":
            ElementTree.fromstring(data)
        elif path.suffix in {".yml",".yaml"}:
            workflow = yaml.load(data, Loader=yaml.BaseLoader)
            if name.startswith(".github/workflows/"):
                require(workflow.get("jobs") and workflow.get("on"), f"Invalid workflow: {name}")
    print("Tracked paths checked:", len(files))
    source = Path("CEX.cs").read_text(encoding="utf-8-sig")
    literal = r'new Version\("(\d+\.\d+\.\d+)"\)'
    first = re.search(literal, source)
    current = re.search(r'CurrentVersion\s*=\s*'+literal, source)
    require(first and current and first[1] == current[1], "Workflow version and updater disagree")
    require(not re.search(r'"(?:CUCKOO )?v\d+\.\d+\.\d+"', source), "Hardcoded UI version")
    manifest = json.loads(Path("update-exe.json").read_text(encoding="utf-8-sig"))
    require(re.fullmatch(r"\d+\.\d+\.\d+", manifest["version"]), "Invalid release version")
    require(re.fullmatch(r"[a-fA-F0-9]{64}", manifest["sha256"]), "Invalid release digest")
    require(str(manifest.get("force_rollback","false")).lower() in ("true","false"), "Invalid rollback flag")
    print("Source", current[1], "published manifest", manifest["version"])


def check_csharp():
    windows = os.name == "nt"
    compiler = os.environ.get("CSC") or (str(Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe") if windows else "mcs")
    refs = ["System.Windows.Forms", "System.Drawing", "System.Web.Extensions",
            "System.IO.Compression", "System.IO.Compression.FileSystem"]
    flags = [compiler, "-nologo", "-warnaserror", "-codepage:65001"] + ["-r:"+r+".dll" for r in refs]
    tests = sorted(Path("tests").rglob("*Tests.cs"))
    require({"InnTests","BaekchilReminderTests","UpdateTests"} <= {t.stem for t in tests}, "Missing C# suite")
    with tempfile.TemporaryDirectory() as folder:
        exe = Path(folder) / "application.exe"
        run(*flags, "-target:winexe", "-out:"+str(exe), "CEX.cs")
        for test in tests:
            exe = Path(folder) / (test.stem+".exe")
            run(*flags, "-out:"+str(exe), "-main:"+test.stem, "CEX.cs", str(test))
            run(*([] if windows else ["mono"]), str(exe))


if __name__ == "__main__":
    check_sources()
    check_csharp()
    require(not cv2.dnn.readNetFromONNX("hanja_v3.onnx").empty(), "Empty Hanja model")
    run(sys.executable, "engine.py", "--live", "--bridge", "--output", "unused", "--help")
    result = unittest.TextTestRunner(verbosity=2).run(unittest.defaultTestLoader.discover("tests"))
    require(result.testsRun and result.wasSuccessful() and not result.skipped, "Python test failure or skip")
