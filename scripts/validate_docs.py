from pathlib import Path
import re
import sys

root = Path("docs")
errors = []
for document in root.glob("*.md"):
    content = document.read_text(encoding="utf-8")
    for target in re.findall(r"\[[^\]]+\]\(([^)#]+)(?:#[^)]+)?\)", content):
        if target.startswith(("http://", "https://", "mailto:")):
            continue
        if not (document.parent / target).exists():
            errors.append(f"{document}: missing {target}")

if errors:
    print("\n".join(errors))
    sys.exit(1)

print("All local Markdown links resolve.")
