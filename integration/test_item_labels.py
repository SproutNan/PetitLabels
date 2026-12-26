"""Run the standalone inventory tests without polluting the agent's import path."""
from pathlib import Path
import subprocess
import sys


def test_item_labels_offline():
    script = Path(__file__).resolve().parents[1] / "scripts" / "item_labels" / "test_collection.py"
    subprocess.run([sys.executable, "-B", "-I", str(script)], check=True, timeout=60)
