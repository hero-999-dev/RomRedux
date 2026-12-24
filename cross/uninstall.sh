#!/bin/sh
# Opens RomRedux, which asks and then removes itself, its settings, history and schedules.
exec "$(dirname -- "$0")/RomRedux" --uninstall
