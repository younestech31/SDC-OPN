#!/usr/bin/env bash
# =============================================================================
# ComptaOPN — User-Space .NET 10 SDK Auto-Provisioner for Google AI Studio
# =============================================================================
# Google AI Studio's web-builder sandbox runs as an unprivileged container user
# and blocks root/apt-get installations. This script transparently provisions
# the official .NET 10 SDK completely in user-space ($REPO_ROOT/.dotnet or
# $XDG_CACHE_HOME/dotnet) with zero root privileges required, idempotent SDK
# version detection, atomic lockfile concurrency safety, and NuGet user-space
# caching.
#
# Usage:
#   bash scripts/ensure-dotnet.sh [--soft] [--print-dotnet-path]
# =============================================================================

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
REQUIRED_CHANNEL="${DOTNET_CHANNEL:-10.0}"
SOFT_MODE=0
PRINT_PATH_ONLY=0

for arg in "$@"; do
  case "$arg" in
    --soft)
      SOFT_MODE=1
      ;;
    --print-dotnet-path)
      PRINT_PATH_ONLY=1
      ;;
  esac
done

log_info() {
  if [[ "$PRINT_PATH_ONLY" -eq 0 ]]; then
    echo "[ComptaOPN/.NET] $*" >&2
  fi
}

has_dotnet_10_sdk() {
  local bin="$1"
  if [[ ! -x "$bin" ]]; then
    return 1
  fi
  "$bin" --list-sdks 2>/dev/null | grep -Eq '^10\.[0-9]+\.[0-9]+'
}

resolve_install_dir() {
  if [[ -n "${DOTNET_INSTALL_DIR:-}" ]]; then
    echo "$DOTNET_INSTALL_DIR"
    return
  fi
  if mkdir -p "$REPO_ROOT/.dotnet" 2>/dev/null && [[ -w "$REPO_ROOT/.dotnet" ]]; then
    echo "$REPO_ROOT/.dotnet"
    return
  fi
  local cache_base="${XDG_CACHE_HOME:-${HOME:-/tmp}/.cache}"
  mkdir -p "$cache_base/comptaopn-dotnet"
  echo "$cache_base/comptaopn-dotnet"
}

export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
export NUGET_PACKAGES="${NUGET_PACKAGES:-$REPO_ROOT/.nuget/packages}"

# 1. If DOTNET_INSTALL_DIR is explicitly specified, prefer its SDK over system PATH.
if [[ -n "${DOTNET_INSTALL_DIR:-}" ]] && has_dotnet_10_sdk "${DOTNET_INSTALL_DIR}/dotnet"; then
  if [[ "$PRINT_PATH_ONLY" -eq 1 ]]; then
    echo "${DOTNET_INSTALL_DIR}/dotnet"
  else
    log_info "Using explicitly configured user-space .NET 10 SDK at: ${DOTNET_INSTALL_DIR}/dotnet"
  fi
  exit 0
fi

# 2. Check existing system or PATH dotnet.
if command -v dotnet >/dev/null 2>&1; then
  SYSTEM_DOTNET="$(command -v dotnet)"
  if has_dotnet_10_sdk "$SYSTEM_DOTNET"; then
    if [[ "$PRINT_PATH_ONLY" -eq 1 ]]; then
      echo "$SYSTEM_DOTNET"
    else
      log_info "Detected pre-installed .NET 10 SDK at: $SYSTEM_DOTNET"
    fi
    exit 0
  fi
fi

# 3. Check cached user-space .NET 10 SDK installation.
INSTALL_DIR="$(resolve_install_dir)"
LOCAL_DOTNET="$INSTALL_DIR/dotnet"

if has_dotnet_10_sdk "$LOCAL_DOTNET"; then
  if [[ "$PRINT_PATH_ONLY" -eq 1 ]]; then
    echo "$LOCAL_DOTNET"
  else
    log_info "Using cached user-space .NET 10 SDK at: $LOCAL_DOTNET"
  fi
  exit 0
fi

# 3. Acquire atomic directory lock so parallel npm lifecycle hooks never collide.
mkdir -p "$INSTALL_DIR"
LOCK_DIR="$INSTALL_DIR/.comptaopn-install.lock"
WAIT_SECONDS=0
while ! mkdir "$LOCK_DIR" 2>/dev/null; do
  if has_dotnet_10_sdk "$LOCAL_DOTNET"; then
    break
  fi
  if [[ "$WAIT_SECONDS" -ge 180 ]]; then
    rm -rf "$LOCK_DIR" 2>/dev/null || true
    break
  fi
  sleep 2
  WAIT_SECONDS=$((WAIT_SECONDS + 2))
done

cleanup_lock() {
  rmdir "$LOCK_DIR" 2>/dev/null || true
}
trap cleanup_lock EXIT

if has_dotnet_10_sdk "$LOCAL_DOTNET"; then
  if [[ "$PRINT_PATH_ONLY" -eq 1 ]]; then
    echo "$LOCAL_DOTNET"
  fi
  exit 0
fi

log_info "Provisioning .NET ${REQUIRED_CHANNEL} SDK in user-space ($INSTALL_DIR) — no root/sudo needed..."

# In --soft mode (npm postinstall), perform a fast 3s reachability check first
# so restricted/offline build environments do not stall on multi-attempt retries.
if [[ "$SOFT_MODE" -eq 1 ]]; then
  if ! curl --connect-timeout 3 --max-time 5 -fsSI "https://builds.dotnet.microsoft.com/dotnet/Sdk/${REQUIRED_CHANNEL}/latest.version" >/dev/null 2>&1; then
    log_info "Notice: .NET 10 SDK feed unreachable during npm postinstall; deferring automatic user-space install to server startup."
    exit 0
  fi
fi

INSTALLER_SH="$SCRIPT_DIR/dotnet-install.sh"
if [[ ! -f "$INSTALLER_SH" ]]; then
  log_info "Downloading official dotnet-install.sh..."
  curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$INSTALLER_SH"
  chmod +x "$INSTALLER_SH"
fi

INSTALL_OK=0
if bash "$INSTALLER_SH" --channel "$REQUIRED_CHANNEL" --quality GA --install-dir "$INSTALL_DIR" --no-path >&2; then
  INSTALL_OK=1
elif [[ -f "$REPO_ROOT/global.json" ]] && grep -q '"sdk"' "$REPO_ROOT/global.json"; then
  if bash "$INSTALLER_SH" --jsonfile "$REPO_ROOT/global.json" --install-dir "$INSTALL_DIR" --no-path >&2; then
    INSTALL_OK=1
  fi
fi

if [[ "$INSTALL_OK" -eq 1 ]] && has_dotnet_10_sdk "$LOCAL_DOTNET"; then
  log_info "Successfully installed .NET 10 SDK in user-space: $("$LOCAL_DOTNET" --version)"
  if [[ "$PRINT_PATH_ONLY" -eq 1 ]]; then
    echo "$LOCAL_DOTNET"
  fi
  exit 0
fi

if [[ "$SOFT_MODE" -eq 1 ]]; then
  log_info "Notice: .NET 10 SDK download deferred (network feed unreachable during npm postinstall). Will retry automatically on server startup."
  exit 0
fi

log_info "ERROR: Unable to provision .NET 10 SDK in user-space ($INSTALL_DIR). Verify outbound HTTPS access to builds.dotnet.microsoft.com."
exit 1
