# 개발 도구 설정

## 컴파일 확인 — Unity 없이

Unity 에디터를 띄우지 않고 C# **컴파일 에러만** 잡는 방법이다. Unity가 마지막으로 컴파일할 때 남긴 컴파일러 응답 파일(`.rsp`)을 복사해 Unity에 들어 있는 Roslyn으로 다시 돌린다. 에디터 동작·런타임 동작은 확인하지 못한다.

### 재료

| 것 | 위치 |
|---|---|
| 응답 파일 | `Library/Bee/artifacts/<dag>/<어셈블리>.rsp` (`<dag>`는 환경마다 다름, 예: `1900b0aE.dag`) |
| 컴파일러 | `<Unity 설치>/Editor/Data/NetCoreRuntime/dotnet.exe` + `<Unity 설치>/Editor/Data/DotNetSdkRoslyn/csc.dll` (이 프로젝트: `C:/Program Files/Unity/Hub/Editor/6000.3.12f1`) |

코드는 asmdef로 여러 어셈블리에 나뉜다. 아래는 의존 순서다 — 앞 단계가 뒤 단계의 참조가 된다.

| 순서 | 어셈블리 | 참조하는 프로젝트 어셈블리 |
|---|---|---|
| 1 | `Core` | — |
| 2 | `Game` · `Core.Editor` · `Test.FieldOffset.Samples` | Core |
| 3 | `Game.Editor` · `Test.FieldOffset.Editor` | Core·Core.Editor·Game / Core·Game·Samples |
| 4 | `Assembly-CSharp` (asmdef 밖 `Assets/` 코드) | Core·Core.Editor·Game·Game.Editor |
| 5 | `Assembly-CSharp-Editor` (asmdef 밖 `Editor/` 코드) | 위 전부 + Assembly-CSharp |

파일이 어느 어셈블리에 들어가는지는 `grep -l "<파일 경로>" Library/Bee/artifacts/<dag>/*.rsp`로 찾는다. 바뀐 파일이 든 어셈블리와, 그 어셈블리를 참조하는 뒤 단계 어셈블리를 모두 컴파일한다(바뀐 시그니처를 쓰는 쪽이 뒤에 있다).

### 절차

작업 디렉터리는 **프로젝트 루트**다(응답 파일 안의 경로가 상대 경로).

1. 컴파일할 어셈블리의 응답 파일을 임시 폴더로 복사하며 고친다. **Library 쪽 산출물을 덮어쓰지 않고, 방금 만든 결과로 검사하기** 위해서다.
   - `-out:"…"` → 임시 폴더의 `<어셈블리>.dll`.
   - `-refout:"…"` 줄은 지운다(남기면 Unity의 `<어셈블리>.ref.dll`을 덮어쓴다).
   - 프로젝트 어셈블리 참조 `-r:"Library/Bee/artifacts/<dag>/<어셈블리>.ref.dll"` → 임시 폴더에서 앞 단계가 만든 `<어셈블리>.dll`. 바꾸지 않으면 Unity가 예전에 만든 API로 검사해, 바뀐 시그니처를 놓치거나 가짜 에러가 난다.
2. Unity가 마지막으로 컴파일한 뒤 새로 만든 `.cs`는 그 파일이 속할 어셈블리의 응답 파일에만 따옴표 경로로 한 줄씩 추가하고, 지운 파일은 줄을 지운다(두 어셈블리에 넣으면 같은 타입이 두 번 정의돼 가짜 에러가 난다).
   - 응답 파일은 끝에 줄바꿈이 없다. `echo … >>`로 덧붙이기 전에 줄바꿈을 먼저 넣는다(안 넣으면 마지막 줄에 붙어 경로가 깨진다).
3. 위 표의 순서대로 컴파일한다.
4. 판정: 모든 어셈블리가 종료 코드 0이고 출력에 `error`가 없으면 통과. 경고는 이번에 손댄 파일 것만 본다(기존 경고가 많다).

```bash
D=Library/Bee/artifacts/<dag>; S=<임시 폴더>; U="C:/Program Files/Unity/Hub/Editor/6000.3.12f1/Editor/Data"
for a in Core Game Core.Editor Game.Editor Assembly-CSharp Assembly-CSharp-Editor; do   # 필요한 어셈블리만, 위 표 순서로
  sed -e "/^-refout:/d" -e "s#^-out:\".*\"#-out:\"$S/$a.dll\"#" \
      -e "s#^-r:\"$D/\(Core\|Game\|Core.Editor\|Game.Editor\|Test.FieldOffset.Samples\|Assembly-CSharp\)\.ref\.dll\"#-r:\"$S/\1.dll\"#" "$D/$a.rsp" > "$S/$a.rsp"
  "$U/NetCoreRuntime/dotnet.exe" "$U/DotNetSdkRoslyn/csc.dll" @"$S/$a.rsp" > "$S/$a.log" 2>&1; echo "$a exit=$?"
done
grep -h " error " "$S"/*.log
```

치환한 참조가 실제로 임시 폴더를 가리키는지(`grep -- "-r:\"$S" "$S"/*.rsp`)도 본다. 이번에 컴파일하지 않은 어셈블리를 가리키면 그 dll이 없어 에러가 난다 — 그 어셈블리도 컴파일하거나, 그 참조는 치환에서 뺀다.

- **Git Bash에서는 임시 폴더를 `C:/…` 형식으로 쓴다.** csc는 `/c/…` 경로를 `D:\c/…`처럼 잘못 읽어 소스를 못 찾는다(CS2001).
- **작업 트리 변경 중 일부만 커밋할 때는 커밋될 상태로 컴파일한다.** 커밋에서 빼는 `.cs`(`git diff --name-only -- '*.cs'` — 작업 트리와 index가 다른 파일)는 `git show ":<경로>"`로 index 기준본을 임시 폴더에 꺼내고, 응답 파일의 그 파일 줄을 꺼낸 경로로 바꾼다. 스테이징한 뒤 커밋 전에 돌린다.
- **커밋할 상태를 별도 git worktree에서 만들었으면** 컴파일은 그대로 프로젝트 루트에서 한다(worktree엔 `Library`가 없다). 응답 파일의 소스 줄(`"Assets/….cs"`) 중 worktree에 있는 파일은 worktree의 `C:/…` 절대 경로로 바꾸고, worktree에 없는 프로젝트 파일 줄(커밋에서 빼는 새 파일)은 지운다. 저장소 밖 로컬 전용 파일(`Assets/Art/Third Party/` 등)은 그대로 둔다.

### 한계

- 응답 파일은 Unity가 **마지막으로 컴파일한 시점**의 설정이다. 패키지·define·asmdef가 바뀌었으면 Unity를 한 번 열어 컴파일시킨 뒤 다시 복사한다.
- 컴파일 통과 ≠ 동작 확인. 직렬화·에디터 GUI·도메인 리로드 문제는 잡지 못한다.

## Unity MCP (Claude Code 연동)

Claude Code에서 Unity 에디터를 직접 조작하기 위한 연동. 현재는 **Unity 공식 MCP**(릴레이 기반)를 쓴다.

### 구성 요소

| 쪽 | 실체 | 위치 |
|---|---|---|
| 릴레이(서버) | `relay_win.exe --mcp` | `~/.unity/relay/relay_win.exe` (머신 로컬, 리포에 없음) |
| 서버 정의 | `mcpServers.unity-mcp` | `~/.claude.json` 최상위 (유저 스코프) |
| Unity 쪽 | 에디터 내장 기능이 릴레이에 붙음 | Unity 에디터 (별도 `Assets/` 패키지 없음) |

- 서버 정의가 프로젝트가 아니라 **유저 스코프**에 있어, 이 리포의 `.mcp.json`은 `{"mcpServers": {}}`로 **비어 있는 게 정상**이다.
- 도구 프리픽스는 **`mcp__unity-mcp__*`**.

### 켜고 쓰기

평소엔 비연결로 두고(도구 스키마가 컨텍스트를 차지) 필요할 때만 연결한다.

1. Unity 에디터를 연다 → 릴레이에 연결되면 `~/.unity/mcp/connections/`에 항목이 생긴다.
2. Claude Code 세션 재시작 → `mcp__unity-mcp__*` 도구가 로드된다.

세션에 도구가 안 보이면 = 에디터 미연결이거나 세션 재시작 전이다.

### MCP에서 막히거나 조용히 틀리는 것

- **씬을 다시 열면 그 전에 불러 둔 에셋 객체가 무효가 된다.** `EditorSceneManager.OpenScene` 앞에서 `LoadAssetAtPath`로 받아 둔 에셋을 그 뒤 직렬화 필드에 넣으면 에러 없이 `{fileID: 0}`으로 저장된다. 씬을 연 **뒤에** 다시 불러 쓰고, 저장한 씬 파일에서 참조를 확인한다.
- **사용자 상호작용이 걸린 API는 "User interactions are not supported"로 거부된다.** 확인된 것: `AssetDatabase.DeleteAsset`, `EditorSceneManager.SaveScene(scene, path, saveAsCopy: true)`. 지우기는 디스크에서 파일·meta를 지운 뒤 `AssetDatabase.Refresh()`.

### 에셋 배선 — MCP 한계와 YAML 직접 편집

에셋/씬/프리팹의 **일부 값은 MCP 도구로 안 붙는다**(시도해도 실패하거나 조용히 `fileID: 0`). 아래는 **처음부터 `.asset`/`.prefab`/`.unity` YAML을 직접 Edit**하는 게 낭비가 적다.

| 대상 | 대응 |
|---|---|
| `[SerializeReference] List<T>` 요소 | YAML `references.RefIds` 블록 직접 작성 |
| 리스트 요소 추가 (`Array.size`) | YAML로 요소 추가 |
| 오브젝트 참조 주입 (SO/프리팹 참조 필드) | YAML에 `{fileID: 11400000, guid: <asset guid>, type: 2}` 직접 |
| 프리팹 자산 프로퍼티 | `.prefab` YAML 직접 편집 |

**YAML 형식:**
- 오브젝트 참조(SO 자산): `{fileID: 11400000, guid: <32자리 guid>, type: 2}`. (컴포넌트/스크립트 참조는 fileID·type이 다름 — 기존 유사 자산에서 형식 복사.)
- SerializeReference 요소:
  ```
  <listField>:
  - rid: 7000000000000000000        # 임의의 unique long
  references:
    version: 2
    RefIds:
    - rid: 7000000000000000000      # 위 rid와 일치
      type: {class: <ClassName>, ns: <Namespace>, asm: Assembly-CSharp}
      data: { <field>: <value>, ... }
  ```

**조합:** 자산/GameObject **생성은 MCP**(guid·meta 자동), **세부 값 배선은 YAML**. 편집 후 에셋 refresh — 스크립트 추가/삭제는 도메인 리로드로 연결이 끊길 수 있다(정상, 재시도).


### Play 테스트

Unity MCP로 셀프체크·PlayMode 테스트·Play 확인을 돌리는 방법은 → [agent/project/unity-test-harness.md](../agent/project/unity-test-harness.md).
