"""Fetch only changed refs from public Gitea. Never mirror deletions or force-push."""

import subprocess

SOURCE = "https://git.monblog.top/Stick_Mods/stick.plugins.dglab.git"
DEST = "https://github.com/Kruziikloksu/stick.plugins.dglab"


def git(*args):
    return subprocess.check_output(["git", *args], text=True).strip()


def refs(repo):
    lines = git("ls-remote", "--refs", "--heads", "--tags", repo)
    return {
        name: sha for sha, name in (line.split("\t") for line in lines.splitlines())
    }


def sync():
    # "origin" here is the Actions checkout, never the developer's local Gitea origin.
    if git("remote", "get-url", "--push", "origin").removesuffix(".git") != DEST:
        raise RuntimeError("Expected a GitHub Actions checkout")
    source, dest = refs(SOURCE), refs("origin")
    changes = [ref for ref, sha in source.items() if dest.get(ref) != sha]
    if not changes:
        print("Branches and tags are current")
        return

    # Fetch into temporary refs. Never check out or run incoming source code.
    incoming = {ref: "refs/from-gitea/" + ref.removeprefix("refs/") for ref in changes}
    git(
        "fetch",
        "--no-tags",
        "--no-recurse-submodules",
        SOURCE,
        *(f"{ref}:{local}" for ref, local in incoming.items()),
    )
    git(
        "push",
        "--atomic",
        "origin",
        *(f"{local}:{ref}" for ref, local in incoming.items()),
    )
    print(f"Updated {len(changes)} refs")


if __name__ == "__main__":
    sync()
