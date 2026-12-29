# Agentic Nights

<img src="Resources/Brand/agenticnights-starlight-v2.png" width="96" height="96" alt="agenticnights">

Keep the desktop available to agents while physical displays are black. Both platform implementations live on `main` and ship independently.

| Platform | Source version | Build and test |
|---|---|---|
| macOS · Apple silicon | 2.4.2 (24) | [Mac development guide](DEVELOPMENT.md) · `./Scripts/build.sh` and `./Scripts/test.sh` from the repository root |
| Windows · x64 | 0.13 | [Windows guide](windows/README.md#build-and-check) · `.\windows\Build.ps1 -Test` in PowerShell from the repository root |

**macOS guide** · [English](#english) · [한국어](#한국어) &nbsp; **Windows** · [English](windows/README.md)

## English

Screen blackout and sleep prevention for macOS, without a system permission grant.

**2.4.2 · build 24 · macOS 13+ · English / Korean · MIT**

### Install

For the latest published Mac build, download the Apple silicon app from [GitHub Releases](https://github.com/taekimax/agenticnights/releases/latest), unzip it and copy it to Applications. The version on main may be newer. The Mac app uses ad-hoc signing and is not notarized.

To build from source, install Git, Python 3, Xcode Command Line Tools and an internet connection for the pinned Sparkle dependency.

```sh
git clone https://github.com/taekimax/agenticnights.git
cd agenticnights
./Scripts/build.sh
./Scripts/install.sh
open /Applications/agenticnights.app
```

The installer preserves settings and translations and moves the previous app to Trash. Build, installation and launch are separate steps. Current verification and delivery results are recorded in the [2.0 delivery record](docs/no-permission-delivery-2026-11-02.md).

### Controls

| Action | Result |
| --- | --- |
| Left-click the star | Black Out Now by default; choose Open menu or Turn sleep prevention on or off in Settings |
| Right-click the star | Open the menu |
| Control+Option+Command+B | Black out the screen or end blackout; change the shortcut in Settings |
| Change a setting | Apply immediately; minute fields apply on Return or leaving the field |

### Blackout

Automatic Blackout starts after **10 minutes of physical inactivity** by default. Keyboard, mouse and trackpad activity restarts the wait. Normal synthetic agent input does not postpone it. Choose a delay from the menu or enter 5–1440 minutes in Settings. Saved shorter delays become five minutes. Invalid input keeps the previous value and displays an error.

Blackout zeros the display gamma ramps so compatible agents can still capture and use the desktop. Ending or suspending blackout restores the saved ramps. DisplayLink is unsupported.

**Click to end blackout.** Mouse movement, scrolling and typing leave it in place. Keyboard input and the first click pass through to the front app. Normal synthetic agent clicks leave blackout in place; agents sending hardware-source events may be treated as human input.

Enable **Require Touch ID or password to end the blackout** to use macOS authentication for protected app actions. During the authentication prompt, a non-interactive black backdrop hides the desktop behind macOS dialogs. Cancelling authentication returns to blackout. The app does not take focus from macOS. Turning protection off also requires authentication. System shutdown and logout proceed normally. If the account has no login password, an active blackout ends without authentication.

Turning on VoiceOver during blackout requests macOS login lock. Sleep, native lock and session changes restore display output. System wake or confirmed macOS lock clears the app cover. The full idle delay starts when the desktop is available again. A display-only wake or user switch can still require a click and authentication. Restart always starts app-unlocked. This is a personal screen-hiding utility, not a replacement for macOS login lock.

After first running this version or changing macOS builds, automatic blackout stays paused until you select **Resume Auto Blackout After macOS Setup**. Launch at login and Prevent Sleep continue normally.

### Sleep prevention

**Prevent Sleep** works on AC power or at 20% battery and above. Below 20% or when the power reading is unknown, the app releases both sleep and display requests. macOS can sleep normally. Manual and automatic blackout still work. If protected blackout is already active when power falls below 20%, the app requests macOS lock. New protected blackouts can still start. Returning to eligible power resumes any time left on the original timer.

The menu groups actions under **Now**, **Automatic**, **Power** and **App**. While preventing sleep in your active session, the app keeps all displays awake by default. With external displays only, **Display Power** can allow macOS display sleep. This may interrupt agent access. A built-in or uncertain display temporarily overrides that choice.

Choose **No Limit** or a duration of 1–1440 minutes. The duration starts when enabled and does not change with keyboard or mouse activity. Changing a running duration restarts it from that moment. Its deadline survives app restarts. When it expires, macOS settings apply again. There are no scheduled hours. Closing the lid can still put the Mac to sleep.

### Open at login

Turn on **Open at login** in Settings to start agenticnights whenever you log in, including after a restart or after macOS ends your session. macOS stores this as a login item; manage or remove it in System Settings › General › Login Items. If macOS asks for approval, Settings shows **Open Login Items…**. Off by default.

### App updates

Right-click the star and choose **Check for Updates…**. Automatic checks run silently about once a day, including during blackout. They default to on and respect your existing choice. Toggle them in the menu or Settings. Settings shows the installed version, any available update and the last successful check.

A dot at the lower right of the star means an update is available. Choose **Review Update…** while the session is open and the displays are visible. Sparkle verifies the signed download and asks when to install and restart. Only the interactive update session pauses blackout. After you approve a download, deferring restart can install it at quit.

### Language and upgrades

Edit files in `~/Library/Application Support/agenticnights/Translations/`, then restart. `language.txt` accepts `auto`, `en`, `ko` or a custom language code. To add a language, copy [en.json](Resources/Translations/en.json) to `<code>.json`; preserve keys and `{placeholders}`. Missing or invalid entries fall back to bundled text. Previously exported default wording updates in memory; your files and custom edits are preserved.

Existing authentication preferences move to macOS account authentication. The retired app credential is removed once. Sleep prevention keeps the display on when importing older settings. Old icon actions map to the corresponding single action; obsolete daily hours and movement dismissal are removed.

### Development and license

[Development](DEVELOPMENT.md) · [MIT](LICENSE) · [Third-party notices](THIRD_PARTY_NOTICES.md)

## 한국어

시스템 권한 허용 없이 사용하는 macOS 화면 가리기·잠자기 방지 앱입니다.

**2.4.2 · 빌드 24 · macOS 13 이상 · 영어 / 한국어 · MIT**

### 설치

[GitHub Releases](https://github.com/taekimax/agenticnights/releases/latest)에서 Apple Silicon용 앱을 받아 압축을 풀고 응용 프로그램 폴더로 옮기세요. 소스 버전은 배포 버전보다 최신일 수 있습니다. Mac 앱은 임시 서명을 사용하며 Apple 공증을 받지 않았습니다.

소스에서 빌드하려면 Git, Python 3, Xcode Command Line Tools와 Sparkle 다운로드를 위한 인터넷 연결이 필요합니다.

```sh
git clone https://github.com/taekimax/agenticnights.git
cd agenticnights
./Scripts/build.sh
./Scripts/install.sh
open /Applications/agenticnights.app
```

설치 프로그램은 설정과 번역 파일을 보존하고 이전 앱을 휴지통에 보관합니다. 빌드·설치·실행은 별도 단계입니다. 이번 버전의 검증과 배포 결과는 [2.0 배포 기록](docs/no-permission-delivery-2026-11-02.md)에 정리합니다.

### 조작

| 조작 | 동작 |
| --- | --- |
| 별빛 아이콘 좌클릭 | 기본값은 지금 화면 가리기. 설정에서 메뉴 열기 또는 잠자기 방지 켜기·끄기로 변경 |
| 별빛 아이콘 우클릭 | 항상 메뉴 열기 |
| Control+Option+Command+B | 화면 가리기·해제. 설정에서 단축키 변경 가능 |
| 설정 변경 | 즉시 적용. 분 입력 칸은 Return을 누르거나 다른 칸으로 옮기면 적용 |

### 화면 가리기

기본값은 **10분 동안 사용하지 않으면 자동으로 화면 가리기**입니다. 키보드·마우스·트랙패드 입력이 있으면 대기 시간이 다시 시작됩니다. 일반적인 에이전트 입력은 대기 시간을 연장하지 않습니다. 메뉴에서 대기 시간을 고르거나 설정에서 5–1440분을 입력하세요. 기존 5분 미만 설정은 5분으로 조정됩니다. 잘못된 입력은 이전 값을 유지하고 오류를 표시합니다.

디스플레이 감마를 0으로 만들어 화면을 가립니다. 호환되는 에이전트는 계속 화면을 캡처하고 조작할 수 있습니다. 해제하거나 일시 중지하면 저장한 감마를 복원합니다. DisplayLink는 지원하지 않습니다.

**클릭하면 화면 가리기를 해제합니다.** 마우스 이동·스크롤·키 입력으로는 해제하지 않습니다. 키 입력과 첫 클릭은 맨 앞 앱에 그대로 전달됩니다. 일반적인 에이전트 클릭은 무시하지만, 하드웨어 출처로 입력하는 에이전트는 사람 입력으로 판정될 수 있습니다.

**화면 가리기 해제 시 Touch ID 또는 암호 요구**를 켜면 앱의 보호 동작에 macOS 인증이 필요합니다. 인증 중에는 macOS 확인창 뒤에 입력을 가로채지 않는 검은 배경을 표시합니다. 인증을 취소하면 다시 화면을 가립니다. 앱은 macOS 확인창의 입력을 빼앗지 않습니다. 보호 설정을 끌 때도 인증이 필요합니다. 시스템 종료·로그아웃은 그대로 진행합니다. 계정에 로그인 암호가 없으면 인증 없이 화면 가리기를 해제합니다.

화면을 가린 동안 VoiceOver를 켜면 macOS 화면 잠금을 요청합니다. 잠자기, macOS 잠금, 사용자 전환 시 화면 출력을 복원합니다. Mac이 잠자기에서 깨어나거나 macOS 잠금이 확인되면 앱의 화면 보호를 해제합니다. 바탕화면으로 돌아오면 대기 시간이 처음부터 다시 시작됩니다. 화면만 꺼졌다 켜지거나 사용자가 전환된 경우 클릭 후 인증이 필요할 수 있습니다. 재시작 시 앱 잠금은 해제됩니다. 개인용 화면 가리기 도구이며 macOS 로그인 잠금을 대신하지 않습니다.

이 버전을 처음 설치하거나 macOS 빌드가 바뀌면 자동 암전이 일시 정지됩니다. 설정 안내를 마친 뒤 메뉴에서 **macOS 설정 완료 후 자동 암전 재개**를 선택하세요. 로그인 시 실행과 잠자기 방지는 계속 동작합니다.

### 잠자기 방지

**잠자기 방지**는 외부 전원 사용 중이거나 배터리 잔량이 20% 이상일 때 동작합니다. 배터리가 20% 미만이거나 전원 상태를 알 수 없으면 Mac과 화면이 평소처럼 잠들 수 있습니다. 수동 및 자동 화면 가리기는 계속 동작합니다. 보호된 화면 가리기 도중 잔량이 20% 미만으로 내려가면 macOS 잠금을 요청합니다. 이후에도 보호된 화면 가리기를 새로 시작할 수 있습니다. 전원이 회복되면 기존 종료 시각까지 남은 시간만큼 잠자기 방지를 재개합니다.

메뉴는 **지금**, **자동 동작**, **전원**, **앱**으로 나뉩니다. 잠자기를 방지하는 동안 기본적으로 모든 화면을 켜 둡니다. 외장 디스플레이만 연결된 경우 **디스플레이 전원**에서 화면 잠자기를 허용할 수 있습니다. 이때 에이전트의 화면 접근이 중단될 수 있습니다. 내장 화면이 있거나 화면 종류를 확인할 수 없으면 일시적으로 화면을 켜 둡니다.

**제한 없음** 또는 1–1440분의 유지 시간을 선택하세요. 켠 시점부터 계산하며 키보드·마우스를 사용해도 종료 시각은 바뀌지 않습니다. 실행 중 유지 시간을 바꾸면 바꾼 시점부터 다시 계산합니다. 앱을 다시 실행해도 종료 시각은 유지됩니다. 시간이 지나면 다시 macOS 설정을 따릅니다. 시간대 지정은 없습니다. 덮개를 닫으면 Mac이 잠들 수 있습니다.

### 로그인 시 열기

설정에서 **로그인 시 열기**를 켜면 로그인할 때마다 agenticnights가 실행됩니다. 재시동 후나 macOS가 세션을 종료한 뒤에도 적용됩니다. macOS가 로그인 항목으로 관리하며, 시스템 설정 › 일반 › 로그인 항목에서 확인하거나 제거할 수 있습니다. macOS가 승인을 요구하면 설정에 **로그인 항목 열기…** 버튼이 표시됩니다. 기본값은 꺼짐입니다.

### 앱 업데이트

별빛 아이콘을 우클릭하고 **업데이트 확인…**을 선택하세요. 자동 확인은 하루에 한 번 정도 화면 가리기 중에도 조용히 실행됩니다. 기본값은 켜짐이며 기존 설정은 유지됩니다. 메뉴나 설정에서 자동 확인을 변경할 수 있습니다. 설정에는 설치된 버전, 사용할 수 있는 업데이트와 마지막 확인 성공 시각이 표시됩니다.

별빛 아이콘 오른쪽 아래에 점이 나타나면 업데이트가 있습니다. 화면 가리기를 해제한 뒤 **업데이트 보기…**를 선택하세요. Sparkle이 다운로드한 파일의 서명을 검증하며 설치와 재시작은 사용자가 결정합니다. 업데이트 창을 열었을 때만 화면 가리기가 일시 중지됩니다. 다운로드를 승인한 뒤 재시작을 미루면 앱 종료 시 설치될 수 있습니다.

### 언어와 업그레이드

`~/Library/Application Support/agenticnights/Translations/`의 파일을 편집하고 재실행하세요. `language.txt`는 `auto`, `en`, `ko` 또는 사용자 지정 언어 코드를 받습니다. 언어를 추가하려면 [en.json](Resources/Translations/en.json)을 `<code>.json`으로 복사하고 키와 `{placeholders}`를 유지하세요. 없거나 잘못된 항목은 앱에 포함된 문구를 사용합니다. 이전 기본 문구는 파일을 덮어쓰지 않고 새 문구로 표시하며, 사용자 편집은 보존합니다.

이전 인증 설정은 macOS 계정 인증으로 이전하고, 앱 전용 인증 정보는 한 번 삭제합니다. 이전 잠자기 방지 설정은 디스플레이 켜 두기를 켠 상태로 가져옵니다. 아이콘 동작은 해당하는 단일 동작으로 이전하며, 시간대 지정과 마우스 이동 해제 설정은 제거합니다.

### 개발·라이선스

[개발 문서](DEVELOPMENT.md) · [MIT](LICENSE) · [외부 코드 출처](THIRD_PARTY_NOTICES.md)
