"""Output folder checks while other workers create folders."""

import ntpath
import os

import pytest

from svmbuild.paths import is_within


@pytest.mark.skipif(os.name != "nt", reason="Windows path resolution")
def test_a_folder_created_during_the_check_stays_inside(tmp_path, monkeypatch):
    # realpath keeps its \\?\ prefix when the error for a missing path changes between its two lookups, as it does
    # when another worker creates svmap/ in between.
    out = tmp_path / "build"
    out.mkdir()
    real = ntpath._getfinalpathname
    calls = []

    def lookup(path):
        if str(path).endswith("BNK11"):
            calls.append(path)
            if len(calls) == 2:
                (out / "svmap").mkdir()
        return real(path)

    monkeypatch.setattr(ntpath, "_getfinalpathname", lookup)
    assert is_within(out / "svmap" / "BNK11", out)
    assert len(calls) >= 2


def test_a_sibling_folder_is_outside(tmp_path):
    out = tmp_path / "build"
    out.mkdir()
    assert not is_within(tmp_path / "build-other" / "BNK11", out)
    assert not is_within(out / ".." / "BNK11", out)
