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
    sequence = int(git("rev-list", "--first-parent", "--count", sha))
    if previous is not None:
        old_sha = previous["version"]
        if previous["schema"] != 1 or not re.fullmatch(r"[0-9a-f]{40}", old_sha):
            raise ValueError("Invalid previous release")
        if old_sha != sha and old_sha not in git("rev-list", "--first-parent", sha).splitlines():
            raise ValueError("The new release does not extend the published master history")
        if "versionSequence" in previous:
            old_sequence = previous["versionSequence"]
            if type(old_sequence) is not int or old_sequence != int(git("rev-list", "--first-parent", "--count", old_sha)):
                raise ValueError("Invalid previous release sequence")
    important, reason = importance(sha)
    # The previous tiered client requires this field next to versionSequence.
    # Always emit zero so that binary can parse the update; new clients ignore it.
    return {"versionSequence": sequence, "minimumSupportedSequence": 0, "important": important, "reason": reason}
