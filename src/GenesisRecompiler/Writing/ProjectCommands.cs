namespace GenesisRecompiler.Writing;

public sealed class ProjectCommands(string projectName, string title)
{
    public IReadOnlyDictionary<string, string> Files()
    {
        return new Dictionary<string, string>
        {
            ["command.play.sh"] = PlayShell(),
            ["command.play.ps1"] = PlayPowerShell(),
            ["command.release.sh"] = ReleaseShell(),
        };
    }

    private string ShellTitle()
    {
        return new string(title.Where(character => character is not ('"' or '$' or '`' or '\\')).ToArray());
    }

    private string PlayShell()
    {
        return $$"""
            #!/usr/bin/env bash
            set -uo pipefail

            project_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
            pause_after=1

            if [[ ${1:-} == --run ]]; then
              shift
            elif [[ ${1:-} == --no-terminal ]]; then
              pause_after=0
              shift
            elif [[ ! -t 1 ]] && command -v x-terminal-emulator >/dev/null 2>&1; then
              exec x-terminal-emulator -e bash "$project_dir/${BASH_SOURCE[0]##*/}" --run "$@"
            fi

            cd -- "$project_dir"

            result=0
            dotnet run -c Release --project {{projectName}}.csproj -- "$@" || result=$?
            if (( result == 0 )); then
              printf '\nGame stopped.\n'
            else
              printf '\nGame stopped with exit code %d. See crash.txt\n' "$result" >&2
            fi
            if (( pause_after )) && [[ -t 0 ]]; then
              printf 'Press Enter to close this window...'
              read -r _
            fi
            exit "$result"

            """;
    }

    private string PlayPowerShell()
    {
        return $$"""
            $ErrorActionPreference = "Stop"
            Set-Location -LiteralPath $PSScriptRoot
            dotnet run -c Release --project {{projectName}}.csproj -- @args
            if ($LASTEXITCODE -ne 0) {
                Write-Host ""
                Write-Host "Game stopped with exit code $LASTEXITCODE. See crash.txt"
                Read-Host "Press Enter to close"
            }

            """;
    }

    private string ReleaseShell()
    {
        return $$"""
            #!/usr/bin/env bash
            set -euo pipefail

            target_host=""
            target_folder=""
            target_runtime="win-x64"

            sdl_version="2.32.10"
            sdl_zip_sha256="6cf9706eefd0a4a06dc764007934d428afaf029fabdd408a9e646048c91e18fb"
            sdl_dll_sha256="b37740a72a7a9706216df9f0134894bb7a850b356fd149398c67d874cbcfacb4"
            game_name="{{ShellTitle()}}"
            program_name="{{projectName}}"

            project_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
            settings="$project_dir/command.release.settings"
            if [[ -f $settings ]]; then
              source "$settings"
            fi

            usage() {
              cat <<EOF
            command.release.sh [COMMAND] [OPTIONS]

            COMMANDS
              release            (default) publish $game_name if anything changed and push the changed files to the target;
                                 include rom.bin and editable graphics, sounds and Z80 programs from resources/ when present
              show               print the target

            OPTIONS (defaults at the top of this script, then command.release.settings next to it)
              --host USER@HOST   ssh target; "" or local for a folder on this machine   (now: ${target_host:-local})
              --folder PATH      game folder on the target                              (now: ${target_folder:-none})
              --runtime RID      win-x64, linux-x64 ...                                 (now: $target_runtime)
              --full             push every file, not only the changed ones
            EOF
            }

            command_name="release"
            if [[ $# -gt 0 && ${1:-} != --* ]]; then
              command_name=$1
              shift
            fi

            full_push=0
            while [[ $# -gt 0 ]]; do
              case $1 in
                --host) target_host=$2; shift 2 ;;
                --folder) target_folder=$2; shift 2 ;;
                --runtime) target_runtime=$2; shift 2 ;;
                --full) full_push=1; shift ;;
                -h|--help) usage; exit 0 ;;
                *) usage; exit 2 ;;
              esac
            done
            if [[ $target_host == local ]]; then
              target_host=""
            fi

            windows_target() {
              [[ $target_runtime == win-* ]]
            }

            remote() {
              ssh -o BatchMode=yes "$target_host" "$1"
            }

            windows_path() {
              printf '%s' "${1//\//\\}"
            }

            sdl_for_windows() {
              local cache="$project_dir/artifacts/release/sdl2-$sdl_version"
              if [[ ! -f $cache/SDL2.dll ]]; then
                mkdir -p "$cache"
                curl -fsSL -o "$cache/sdl2.zip" "https://github.com/libsdl-org/SDL/releases/download/release-$sdl_version/SDL2-$sdl_version-win32-x64.zip"
                echo "$sdl_zip_sha256  $cache/sdl2.zip" | sha256sum -c --quiet
                unzip -q -o "$cache/sdl2.zip" -d "$cache"
              fi
              echo "$sdl_dll_sha256  $cache/SDL2.dll" | sha256sum -c --quiet
              printf '%s' "$cache"
            }

            release() {
              if [[ -z $target_folder ]]; then
                echo "no target folder: pass --folder or set target_folder in command.release.settings" >&2
                exit 2
              fi

              local stage="$project_dir/artifacts/release/$target_runtime"
              local manifests="$project_dir/artifacts/release/manifests"
              local key
              key=$(printf '%s|%s|%s' "${target_host:-local}" "$target_folder" "$target_runtime" | sha256sum | cut -c1-16)
              local manifest="$manifests/$key.txt"

              echo "build: dotnet publish $program_name ($target_runtime)"
              dotnet publish "$project_dir/$program_name.csproj" -c Release -r "$target_runtime" --self-contained -o "$stage" -v quiet -nologo
              if [[ -f $project_dir/rom.bin ]]; then
                cp "$project_dir/rom.bin" "$stage/rom.bin"
              fi
              if [[ -d $project_dir/resources ]]; then
                (
                  cd "$project_dir"
                  find resources -type f \( \
                    -path 'resources/resources.txt' -o -path 'resources/sounds.txt' -o \
                    -path 'resources/graphics/*.png' -o -path 'resources/graphics/*.layout.txt' -o \
                    -path 'resources/palettes/*.txt' -o -path 'resources/sounds/*.wav' -o \
                    -path 'resources/z80/*.txt' \
                  \) -exec cp --parents -t "$stage" {} +
                )
              fi
              if windows_target; then
                local sdl
                sdl=$(sdl_for_windows)
                cp "$sdl/SDL2.dll" "$sdl/README-SDL.txt" "$stage/"
                printf '@echo off\r\ncd /d "%%~dp0"\r\n{{projectName}}.exe %%*\r\nif errorlevel 1 (\r\n  echo.\r\n  echo Game stopped with an error. See crash.txt\r\n  pause\r\n)\r\n' > "$stage/play.bat"
              else
                printf '#!/usr/bin/env bash\ncd -- "$(dirname -- "${BASH_SOURCE[0]}")" && exec ./{{projectName}} "$@"\n' > "$stage/play.sh"
                chmod +x "$stage/play.sh"
              fi

              mkdir -p "$manifests"
              local current
              current=$(mktemp)
              (cd "$stage" && find . -type f ! -name '*.tar' -printf '%P\n' | LC_ALL=C sort | xargs -d '\n' sha256sum) > "$current"
              local changed
              changed=$(mktemp)
              if [[ $full_push -eq 1 || ! -f $manifest ]]; then
                cut -c67- "$current" > "$changed"
              else
                LC_ALL=C comm -13 <(LC_ALL=C sort "$manifest") <(LC_ALL=C sort "$current") | cut -c67- > "$changed"
              fi

              local count
              count=$(wc -l < "$changed")
              if [[ $count -eq 0 ]]; then
                echo "up to date: ${target_host:-local}:$target_folder"
                rm -f "$current" "$changed"
                return
              fi

              local package="$project_dir/artifacts/release/update-$key.tar"
              tar -cf "$package" -C "$stage" -T "$changed"
              echo "push: $count changed files ($(du -h "$package" | cut -f1)) to ${target_host:-local}:$target_folder"
              if [[ -z $target_host ]]; then
                mkdir -p "$target_folder"
                tar -xf "$package" -C "$target_folder"
              elif windows_target; then
                local folder
                folder=$(windows_path "$target_folder")
                remote "if not exist \"$folder\" mkdir \"$folder\""
                scp -q "$package" "$target_host:$target_folder/game-update.tar"
                if ! remote "tar -xf \"$target_folder/game-update.tar\" -C \"$target_folder\" && del \"$folder\\game-update.tar\""; then
                  echo "the update did not unpack: is the game still running on the target? Close it and run again." >&2
                  exit 1
                fi
              else
                remote "mkdir -p '$target_folder'"
                scp -q "$package" "$target_host:$target_folder/game-update.tar"
                remote "tar -xf '$target_folder/game-update.tar' -C '$target_folder' && rm '$target_folder/game-update.tar'"
              fi
              rm -f "$package" "$changed"
              mv "$current" "$manifest"
              echo "released to ${target_host:-local}:$target_folder"
            }

            case $command_name in
              release) release ;;
              show)
                echo "host:    ${target_host:-local}"
                echo "folder:  ${target_folder:-none}"
                echo "runtime: $target_runtime"
                ;;
              *) usage; exit 2 ;;
            esac

            """;
    }
}
