"""Install paths reserved for local Windows bundles, never public editor objects."""


def portable_asset(path):
    parts = path.replace("\\", "/").casefold().split("/")
    if parts[0] == "background":
        return True
    return ("/streamingassets/appearance/" in "/" + "/".join(parts)
            and (parts[-1] == "themes.json" or "diamonds" in parts))


def portable_path(path):
    root = path.replace("\\", "/").casefold().split("/", 1)[0]
    return root in {"scripts", "portable.flag"} or portable_asset(path)
