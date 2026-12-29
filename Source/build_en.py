"""Build and test the English portable edition on Windows, Python 3.9+."""
import json
import re
import shutil
import subprocess
import uuid
import zipfile
from pathlib import Path

root = Path(__file__).resolve().parents[1]
src = root / "Source"
messages = json.loads((src / "en.json").read_text(encoding="utf-8"))
messages["Passport_RU.txt"] = "Passport_EN.txt"
labels = {
    "Состояние ПЧ": "Drive state", "Состояние": "State",
    "Влажность (проверить масштаб)": "Humidity (check scale)",
    "Влажность": "Humidity", "Температура": "Temperature",
    "Дискретные входы": "Digital inputs", "Код ПЧ": "Drive code",
    "Версия": "Version", "Задание частоты (слово)": "Frequency setpoint (word)",
    "Пуск 1 / Стоп": "Run 1 / Stop", "Частота": "Frequency", "Пуск-Стоп": "Run/stop",
    "Стенд, датчик 3, запись Sensor03.bus": "Bench, sensor 3, Sensor03.bus",
    "24,6 °C": "24.6 °C",
}


def localize(f, dest):
    data = f.read_text(encoding="utf-8-sig")
    if f.suffix == ".cs":
        # Match complete C# string literals. Preserve whitespace and escape sequences.
        data = ''.join(re.sub(r'"((?:[^"\\]|\\.)*)"',
                      lambda m: '"' + messages.get(m[1], m[1]) + '"', line) for line in data.splitlines(True))
    else:
        for key, value in labels.items():
            data = data.replace(key, value)
    for i, line in enumerate(data.splitlines(), 1):
        if re.search("[А-Яа-яЁё]", line):
            raise ValueError(f"{f.name}:{i} missing translation: {line}")
    dest.parent.mkdir(parents=True, exist_ok=True)
    dest.write_text(data, encoding="utf-8-sig")


def build(work):
    work.mkdir()
    for f in sorted(src.glob("*.cs")):
        localize(f, work / "Source" / f.name)
    for name in ("build.cmd", "test.cmd"):
        shutil.copyfile(src / name, work / "Source" / name)
    for name in ("Map.csv", "Examples/TH-485_Field.bld.json", "Profiles/TH-485.csv",
                 "Profiles/VFD-1.csv", "Profiles/Dacond F100.csv"):
        localize(root / name, work / name)
    for name in ("Sensor03.bus", "Ventilation_R36.blp"):
        shutil.copyfile(root / name, work / name)
    for cmd in ("build.cmd", "test.cmd"):
        subprocess.run(["cmd.exe", "/d", "/c", "Source\\" + cmd], cwd=work, check=True)
    out = root / "bin"
    out.mkdir(exist_ok=True)
    shutil.copyfile(work / "Preview.png", out / "Preview_EN.png")
    for name in ("START_EN.txt", "Passport_EN.txt", "README_EN.md", "docs/Manual_EN.md", "docs/preview-en.png"):
        (work / name).parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(root / name, work / name)
    with zipfile.ZipFile(out / "BusLab485-0.4.3-Windows-EN.zip", "w", zipfile.ZIP_DEFLATED) as z:
        for f in sorted(work.rglob("*")):
            rel = f.relative_to(work)
            if f.is_file() and rel.parts[0] in {"Profiles", "Examples", "docs", "BusLab.exe",
                    "Sensor03.bus", "Map.csv", "Ventilation_R36.blp", "START_EN.txt",
                    "Passport_EN.txt", "README_EN.md"}:
                z.write(f, Path("BusLab485-EN") / rel)


if __name__ == "__main__":
    temp = root / "bin" / uuid.uuid4().hex
    temp.mkdir(parents=True)
    try:
        build(Path(temp) / "BusLab485-EN")
    finally:
        shutil.rmtree(temp)
