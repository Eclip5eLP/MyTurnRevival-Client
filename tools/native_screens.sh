#!/usr/bin/env bash
# Headless regression run of the Windows build: logs in, taps through each screen below, saves a shot per screen and
# counts exceptions. Needs the local test server (server/) and the dev CDN on 10824.
# Usage: tools/native_screens.sh <out dir> [screen ...]     (default: all screens below)
# Output: <out dir>/<screen>.png and .log, and a summary on stdout. Shots are 1561x877 (16:9; batch mode needs an
# explicit -screen-width/-height or it lays the game out for 1721x720).
set -u
cd "$(dirname "$0")/.."
OUT=${1:?out dir}; shift
EXE=build/native/shell/StandaloneWindows64/MyTurnRevival.exe
LOG="$USERPROFILE/AppData/LocalLow/Eclip5e/My Turn Revival/Player.log"
declare -A STEPS=(
  [lobby]=""
  [shop]="OnClickEnterShop"
  [summon]="OnClickEnterDrawCard"
  [collection]="OnClickEnterCard"
  [card_detail]="OnClickEnterCard,CommonCardItem.OnClick"
  [skins]="OnClickEnterCard,CommonCardItem.OnClick,OnSkinClicked"
  [talents]="OnClickEnterCard,CommonCardItem.OnClick,OnTalentSkillClicked"
  [chronicles]="OnClickEnterCareer"
  [tasks]="OnClickEnterTask"
  [modes]="OnClickSelectLobbyType"
  [settings]="OnClickSetting"
  [profile]="OnClickProfile"
  [mail]="OnClickMail"
  [friends]="OnClickSocial"
  [circle]="OnClickCircle"
  [leaderboard]="OnClickEnterRankA"
  [news]="OnClickNotice"
  [deck]="OnClickEnterCard,OnClickEditDeck"
  [lineup]="OnClickStartGame"
  [battle]="OnClickStartGame,OnClickFight"
)
SCREENS=("$@"); [ ${#SCREENS[@]} -eq 0 ] && SCREENS=(lobby shop summon collection card_detail skins talents chronicles tasks modes settings profile mail friends circle leaderboard news lineup battle)
mkdir -p "$OUT"
for s in "${SCREENS[@]}"; do
  delay=28; [ "$s" = battle ] && delay=60
  args=(-batchmode -screen-width 1920 -screen-height 1080 -autoLogin 6 -shot "$OUT/$s.png" -shotDelay $delay -quitAfterShot)
  [ -n "${STEPS[$s]}" ] && args+=(-autoClick "${STEPS[$s]}")
  timeout 240 "$EXE" "${args[@]}" >/dev/null 2>&1
  cp "$LOG" "$OUT/$s.log"
  n=$(grep -c "Exception" "$OUT/$s.log")
  miss=$(grep -o "autoClick [A-Za-z.]*: no active component" "$OUT/$s.log" | head -1)
  first=$(grep -m1 -A2 "Exception" "$OUT/$s.log" | tr '\n' ' ' | cut -c1-220)
  echo "$s: $n exceptions ${miss:+($miss)} ${first}"
done
