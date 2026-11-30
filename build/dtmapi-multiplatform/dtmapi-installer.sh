#!/usr/bin/env bash
set -u

script_dir="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd -P)" || exit 1
host="$script_dir/Content/DTMAPIInstaller/hosts/linux-x64/dtmapi-installer"
message() {
    case "${LC_ALL:-${LC_MESSAGES:-${LANG:-}}}" in
        zh*) printf '%s\n' "$1" >&2 ;;
        *) printf '%s\n' "$2" >&2 ;;
    esac
}

if [[ ! -f "$host" ]]; then
    message "安装包不完整，缺少：$host" "The download is incomplete. Missing: $host"
    exit 127
fi
if [[ ! -x "$host" ]] && ! chmod u+x -- "$host"; then
    message '请把整个安装包复制到允许执行的文件夹，再运行安装器。' 'Copy the complete package to a folder that allows execution and run the installer again.'
    exit 126
fi
"$host" "$@"
code=$?
if [[ $code -eq 126 ]]; then
    message '请把整个安装包复制到允许执行的文件夹，再运行安装器。' 'Copy the complete package to a folder that allows execution and run the installer again.'
fi
exit "$code"
