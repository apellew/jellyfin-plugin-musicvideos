# Test Jellyfin

A **throwaway** Jellyfin 12.4 in Docker, with the plugin and generated one-second
sample videos. It is for testing only: never point these scripts at a real server.

```bash
./build.sh --no-test
bash scripts/e2e/up.sh <workdir>          # http://127.0.0.1:18096, container jf-mv-e2e
export JF_TOKEN_FILE=<workdir>/token
python3 scripts/e2e/jf.py setup           # wizard, test user, Music Videos library
python3 scripts/e2e/jf.py scan
python3 scripts/e2e/jf.py items
docker rm -f jf-mv-e2e                    # when done
```

- **Login:** user `e2e`, password `e2e-test-only` (set by `jf.py setup`). It is a
  test credential for a server bound to `127.0.0.1` only.
- `<workdir>` holds `config/`, `cache/` and `media/` (the sample videos, made by
  `make-media.sh`). Delete it to start again.
- `jf.py config '{"Mode":"MusicBrainz"}'` switches mode; `jf.py refresh
  default|missing|replace` refreshes every video; `jf.py fetcher on|off` turns
  the plugin on or off for the library (restart the container after);
  `jf.py lock <path fragment>` locks a title; `jf.py install <manifest url>`
  installs from a plugin repository.
- `NO_PLUGIN=1 up.sh` starts without the plugin, to test installing it from a
  manifest. `JF_FETCHER=off jf.py setup` makes the library with the fetcher off.
