"""Publish public Gitea releases on GitHub. Never send credentials to the source."""

import hashlib
import json
import os
import re
from pathlib import Path
from tempfile import TemporaryDirectory
from urllib.parse import quote
from urllib.request import Request, urlopen

SOURCE = "https://git.monblog.top/Stick_Mods/stick.plugins.dglab"
GITEA = SOURCE.replace("/Stick_Mods/", "/api/v1/repos/Stick_Mods/")
REPO = "Kruziikloksu/stick.plugins.dglab"
API = f"https://api.github.com/repos/{REPO}"
UPLOAD = f"https://uploads.github.com/repos/{REPO}"


def github(path, method="GET", data=None):
    url = API + path
    headers = {}
    if isinstance(data, Path):
        url = UPLOAD + path
        headers["Content-Type"] = "application/octet-stream"
        data = data.read_bytes()
    elif data is not None:
        headers["Content-Type"] = "application/json"
        data = json.dumps(data).encode()
    request = Request(url, data=data, method=method, headers=headers)
    request.add_unredirected_header(
        "Authorization", "Bearer " + os.environ["GITHUB_TOKEN"]
    )
    with urlopen(request, timeout=300) as r:
        return json.loads(r.read() or b"null")


def releases(source):
    page = 1
    while True:
        if source:
            with urlopen(f"{GITEA}/releases?limit=50&page={page}", timeout=45) as r:
                rows = json.load(r)
        else:
            rows = github(f"/releases?per_page=100&page={page}")
        if not rows:
            break
        yield from rows
        page += 1


def copy_asset(asset, target, existing):
    name = asset["name"]
    if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9._+-]*", name):
        raise ValueError(f"Unexpected attachment name: {name!r}")
    current = existing.get(name)
    digest = hashlib.sha256()
    with TemporaryDirectory() as tmp:
        path = Path(tmp) / name
        with (
            urlopen(
                f"{SOURCE}/releases/download/{quote(target['tag_name'], safe='')}/{quote(name)}",
                timeout=300,
            ) as src,
            path.open("wb") as out,
        ):
            while chunk := src.read(1024 * 1024):
                digest.update(chunk)
                out.write(chunk)
        if path.stat().st_size != asset["size"]:
            raise ValueError(f"Incomplete source download: {name}")
        expected = "sha256:" + digest.hexdigest()
        if current and current.get("digest") == expected:
            return
        # Verify replacement bytes before retiring a live download. A retry can
        # finish the rename if the previous run was interrupted after deletion.
        staging = "sync-" + digest.hexdigest() + "-" + name
        result = existing.get(staging)
        if not result:
            upload_name = staging if current else name
            result = github(
                f"/releases/{target['id']}/assets?name={quote(upload_name)}",
                "POST",
                path,
            )
        if result.get("digest") != expected:
            raise ValueError(f"Upload digest mismatch: {name}")
        if current:
            github(f"/releases/assets/{current['id']}", "DELETE")
        if result["name"] != name:
            github(f"/releases/assets/{result['id']}", "PATCH", {"name": name})
        print(name, expected, flush=True)


def sync(source, target):
    tag = source["tag_name"]
    assets = sorted(source["assets"], key=lambda a: a["name"])
    # Gitea assigns a new UUID even for replacements of exactly the same size.
    keys = [(a["name"], a["size"], a["uuid"]) for a in assets]
    stamp = hashlib.sha256(json.dumps(keys).encode()).hexdigest()
    body = (source.get("body") or "").replace(
        SOURCE + "/src/tag/", f"https://github.com/{REPO}/tree/"
    )
    body = body.replace(f"/{REPO}/tree/{tag}/", f"/{REPO}/blob/{tag}/")
    body = body.replace(SOURCE + "/", f"https://github.com/{REPO}/")
    metadata = {
        "name": source["name"],
        "prerelease": source["prerelease"],
        "body": body.rstrip() + f"\n\n<!-- gitea-assets:{stamp} -->",
    }
    if (
        target
        and target["draft"]
        and "<!-- gitea-assets:" not in (target.get("body") or "")
    ):
        raise ValueError(f"GitHub already has a separate draft for {tag}")
    if not target:
        # Do not let the release API create a missing tag on the default branch.
        github("/git/ref/tags/" + quote(tag, safe="/"))
        target = github("/releases", "POST", dict(tag_name=tag, draft=True, **metadata))
    existing = {a["name"]: a for a in target["assets"]}
    if (
        not target["draft"]
        and all(target[k] == v for k, v in metadata.items())
        and all(
            existing.get(a["name"], {}).get("size") == a["size"]
            and existing[a["name"]]["state"] == "uploaded"
            for a in assets
        )
    ):
        print(tag, "up to date")
        return
    for asset in assets:
        copy_asset(asset, target, existing)
    published = github(
        f"/releases/{target['id']}", "PATCH", dict(draft=False, **metadata)
    )
    print(published["html_url"], flush=True)


if __name__ == "__main__":
    dest = {row["tag_name"]: row for row in releases(False)}
    for row in reversed(list(releases(True))):
        if not row["draft"]:
            sync(row, dest.get(row["tag_name"]))
