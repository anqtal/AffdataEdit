"""Compute build ordering and presentation metadata for this release commit."""
import re
import subprocess


def git(*args):
    return subprocess.check_output(["git", *args], encoding="utf-8").strip()


def importance(sha):
    tags = git("tag", "--sort=refname", "--points-at", sha, "--list", "important-*").splitlines()
    for tag in tags:
        ref = "refs/tags/" + tag
        if git("cat-file", "-t", ref) != "tag":
            continue
        # %(contents) includes the subject, blank lines and body (and, on signed tags, a signature).
        content = git("for-each-ref", "--format=%(contents)%00%(contents:signature)", ref)
        message, signature = content.split("\0", 1)
        reason = message.rstrip().removesuffix(signature).strip()
        if reason:
            return True, reason
    return bool(tags), ""


def release_fields(sha, previous):
    if not re.fullmatch(r"[0-9a-f]{40}", sha) or git("rev-parse", "HEAD") != sha:
        raise ValueError("Release SHA must be the checked-out commit")
    if git("rev-parse", "--is-shallow-repository") != "false":
        raise ValueError("Release sequences require full Git history")
    history = git("rev-list", "--first-parent", sha).splitlines()
    sequence = len(history)
    if previous is not None:
        old_sha = previous["version"]
        if previous["schema"] != 1 or not re.fullmatch(r"[0-9a-f]{40}", old_sha):
            raise ValueError("Invalid previous release")
        if old_sha not in history:
            raise ValueError("The new release does not extend the published master history")
        if "versionSequence" in previous:
            old_sequence = previous["versionSequence"]
            if type(old_sequence) is not int or old_sequence != sequence - history.index(old_sha):
                raise ValueError("Invalid previous release sequence")
    # Only tags on the release's first-parent chain count. Recover missed releases
    # even when the previous manifest predates this metadata or a build was skipped.
    tagged = set(git("rev-list", "--no-walk=unsorted", "--tags=important-*").splitlines())
    index = next((i for i, commit in enumerate(history) if commit in tagged), None)
    # Keep the current release flag and reason for older clients.
    fields = {"versionSequence": sequence, "minimumSupportedSequence": 0, "important": False, "reason": ""}
    if index is None:
        return fields
    important, reason = importance(history[index])
    if important and index == 0:
        fields.update(important=True, reason=reason)
    elif important:
        # SHA-only installs can identify builds that already include the update.
        fields.update(latestImportantSequence=sequence - index, latestImportantReason=reason,
                      versionsSinceImportant=history[:index + 1])
    return fields
