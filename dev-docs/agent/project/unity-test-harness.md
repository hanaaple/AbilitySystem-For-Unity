# unity-test-harness — Unity에서 테스트 돌리는 절차

**이 프로젝트에서 셀프체크·NUnit·Play 테스트를 돌리고 에디터 GUI를 실제 화면으로 확인하는 Unity 쪽 수단과 제약.** 무엇을 언제 테스트하고 어떻게 판정·보고하는지(테스트 원칙 포함)는 [../core/qa-harness.md](../core/qa-harness.md). 상위: [HARNESS.md](HARNESS.md).
Unity 없이 컴파일만 보는 방법은 → [dev-tools.md](../../dev/dev-tools.md) '컴파일 확인'. Unity MCP 연결은 → 같은 문서 'Unity MCP'.

---

- **Play가 걸린 테스트(Play 확인·PlayMode 테스트)는 입력을 쓰지 않는 테스트여도 시작할 때 아래 '격리'를 모두 적용한다** — 유저의 입력·포커스가 테스트에 닿지 않게 한다.

---

## 셀프체크·PlayMode 테스트

- **셀프체크(에디터):** `EditorApplication.ExecuteMenuItem("Tools/Ability System/Run … Self-Check")` + `Application.logMessageReceived`로 결과 줄(`passed N / failed N`)을 모은다. 새 파일을 만든 뒤엔 `AssetDatabase.Refresh()` 먼저. GA 셀프체크는 `Assets/_Test` 폴더에 임시 에셋을 만든다 — 폴더가 없으면 만들고 돌린다.
  - GA 셀프체크는 `AssetDatabase.SaveAssets()`를 불러 **메모리에서 수정된(dirty) 다른 에셋까지 디스크에 저장한다**(인스펙터에서 바꿔 둔 테스트 GE 값이 이렇게 저장된 적이 있다). 돌린 뒤 `git status`로 에셋 변경을 본다(처리 → qa-harness 4단계 '실행 영향 점검').
- **PlayMode 테스트:** `Assets/Scripts/Test/*PlayModeTest.cs` 컴포넌트를 저장하지 않는 씬에 붙이고 Play → 결과 줄 `[… Self-Check] passed N / failed N`(Editor.log). Aggregator PlayMode는 ASC를 같은 오브젝트에 붙이고 `Assets/_Test/` GE 5개(`GE_DefaultAttributes_PlayModeTest`·`GE_HealthBoost`·`GE_InstantHeal`·`GE_SpeedFromHealth_*`)를 직렬화 필드에 배선한다 — `Setup PlayMode Test` 메뉴는 열린 씬을 저장하므로 쓰지 않는다.
  - 열린 씬에 저장 안 된 변경이 있으면 씬을 바꾸지 않고 임시 씬을 **추가(Additive)**로 열어 거기에 붙인다. Play를 끈 뒤 임시 씬은 저장하지 않고 닫는다.
  - Play 중에 붙일 때는 `SceneManager.CreateScene`으로 런타임 임시 씬을 만들고 `SceneManager.MoveGameObjectToScene`으로 옮겨 붙여도 된다 — Play를 끄면 함께 사라지고 저장되지 않는다. 직렬화 필드 배선은 같은 명령에서 `SerializedObject`로 한다(`Start` 전).
  - 열린 씬에 설정 창이 있으면 포커스가 빠질 때 `timeScale`이 0이 돼 시간 기반 테스트가 멈춘다 — '격리'를 Play 직후 적용해 막는다.
- **임시 에셋 지우기:** MCP에선 `DeleteAsset`이 거부된다 → [dev-tools.md](../../dev/dev-tools.md) 'MCP에서 막히거나 조용히 틀리는 것'.

---

## Play 테스트 — `Unity_RunCommand`에서 통한 방법

- **컴파일 최신 확인:** 연달아 편집하면 Unity가 중간에 컴파일해 Play가 옛 코드로 돈다. Play 전에 `Library/ScriptAssemblies/Assembly-CSharp.dll` 시각이 마지막 편집보다 뒤인지 본다.
- **프레임 진행:** `EditorApplication.update` 콜백에서 `Time.frameCount`가 바뀔 때만 한 단계 진행, 결과는 `Debug.Log`. 한 명령 안 for 루프로 이동을 돌리면 `CharacterController.velocity`가 실제 deltaTime 기준이라 값이 폭주한다.
- **포커스:** 에디터가 포커스를 잃으면 Play 시간이 거의 안 흐른다 → `Application.runInBackground = true`.
- **긴 Play 실행 대기:** 예상 실행 시간을 넘겨도 결과가 오지 않으면 그대로 기다리지 말고 `EditorApplication.isPaused`를 다시 확인한다 — 실행 도중 Play가 저절로 일시정지돼 결과가 오지 않는 채로 기다린 적이 있다(원인 미확인). 멈춰 있으면 콘솔의 Error Pause로 에러에서 멈춘 것인지 먼저 보고 재개한다.
- **격리 — 테스트는 유저의 입력·포커스와 무관하게 돈다**. Play에 **들어간 뒤** 한 명령에서(시작 직후 유저 입력이 새지 않게 `isPaused = true`로 Play에 들어가 격리한 뒤 풀어 준다 — 격리 전 몇 프레임에 진짜 마우스 입력으로 플레이어가 쏴 `Dummy_B`가 맞은 적이 있다):
  1. `InputSystem.settings.backgroundBehavior = IgnoreFocus`, `editorInputBehaviorInPlayMode = AllDeviceInputAlwaysGoesToGameView`. Play 안에서 바꾸면 Play가 끝날 때 패키지가 원래 값으로 되돌린다(`InputSystem.cs` `OnPlayModeChange` — 에디트 모드를 떠날 때 저장, 돌아올 때 복원). **Play 전에 바꾸면 그 값이 "원래 값"으로 저장돼 남는다.**
  2. 진짜 `Keyboard`·`Mouse`를 `InputSystem.DisableDevice`, 테스트용 가상 장치를 `InputSystem.AddDevice<Keyboard>/<Mouse>`로 만들어 그 장치에만 `QueueStateEvent`(여러 프레임 반복).
  3. 설정 창은 **오브젝트째** 끈다(`SettingsMenu.gameObject.SetActive(false)`) — 컴포넌트만 끄면 `OnApplicationFocus`는 여전히 받아 창을 열고 `timeScale` 0으로 만든다.
  4. `EditorApplication.playModeStateChanged`의 `ExitingPlayMode`에서 가상 장치 제거·진짜 장치 `EnableDevice`. Play를 끈 뒤 장치가 켜졌는지·입력 설정이 돌아왔는지 확인한다 — Play를 끈 직후 명령에선 복원 전 값이 읽힐 수 있어 다음 명령에서 다시 본다. 이 처리기가 안 불려 진짜 장치가 꺼진 채 남은 적이 있다 — 한 번은 Play 중 재컴파일로 도메인이 다시 로드돼 처리기가 사라진 것이었다. 그래서 **Play를 끄는 명령 안에서 먼저** 이름이 `Test`로 시작하는 장치를 지우고 꺼진 장치를 `EnableDevice`로 복원한 뒤 `isPlaying = false`로 한다(처리기는 예비로 둔다). 그 전에 `EditorApplication.update` 콜백을 떼거나 끝난 뒤 입력을 넣지 않게 한다 — 지운 장치에 입력을 넣으면 예외가 난다.
     - 결과 수집용으로 건 `Application.logMessageReceived` 구독도 결과를 받은 뒤 해제한다 — 명령 쪽 static에 걸린 채 남은 적이 있다.
     - **Play를 연달아 돌릴 땐** 위 복원 확인을 다음 Play 진입과 한 명령에 묶지 않는다 — 복원을 확인한 뒤 따로 진입한다. 복원 전에 들어가면 남은 테스트 값이 "원래 값"으로 저장돼 Play가 끝나도 남는다(두 번 일어났다).
     - 코드를 임시로 되돌려 Play로 확인할 땐 Play 종료를 확인한 뒤 원래 코드로 복원 편집한다(아래 'Play 중 편집 금지') — 결과를 보자마자 Play 중에 복원한 적이 있다.
- **Play 중엔 `AssetDatabase.Refresh`·코드 편집을 하지 않는다.** Play를 끈 명령 바로 다음 명령에선 아직 `isPlaying`이 참일 수 있다 — 꺼진 것을 따로 확인한 뒤 Refresh한다. Play 중 재컴파일되면 런타임 필드가 비어 null 참조가 쏟아지고(ASC.Update 등) 게임 버그처럼 보인다.
- 테스트 명령마다 위 4의 종료 정리를 넣는다. 빠뜨리면 가상 장치가 남아 다음 명령이 `TestKB1`처럼 이름이 바뀐 장치를 만들고, 이름으로 찾은 옛 장치(꺼짐)에 입력을 넣게 된다.
- **화면 확인:** `Camera.main`을 RenderTexture로 Render → PNG를 scratchpad에 저장 → Read(UI Toolkit 오버레이는 안 찍힌다). UI까지 보려면 `ScreenCapture.CaptureScreenshot`(Game 뷰 크기 그대로). Scene 뷰는 `Unity_Camera_Capture`(카메라 ID 없이). 에디터 창(인스펙터 등)은 아래 '에디터 GUI 확인'.
- **구간(트리거) 테스트에서 순간이동하지 않는다** — `CharacterController`를 껐다 켜 옮기면 `OnTriggerExit`이 오지 않아 구간이 캐릭터를 안에 있는 것으로 남긴다. 들어가는 건 순간이동해도 되지만 나가는 건 입력으로 걸어 나간다.
- **결과 수집:** 콘솔(`Unity_GetConsoleLogs`)을 먼저 본다. `%LOCALAPPDATA%/Unity/Editor/Editor.log` grep은 콘솔이 다른 로그로 덮였을 때만 — Play 동안 Editor.log 크기가 그대로여서 결과 줄을 못 찾은 적이 있다(원인 미확인).

---

## 에디터 GUI 확인 — 실제 화면

**인스펙터·드로어·에디터 창을 만들거나 고치면 실제로 그려진 화면을 보고 확인한다**(원칙 → [../core/qa-harness.md](../core/qa-harness.md) 3단계). Play는 필요 없다.

- **방법(전용 캡처 창):** 메뉴 항목을 단 **임시 에디터 스크립트**에 `EditorWindow`를 하나 두고 —
  1. `OnGUI`에서 대상을 그린다. 에셋·컴포넌트 인스펙터는 `Editor.CreateEditor(대상).OnInspectorGUI()`, 드로어 하나만이면 `EditorGUI.PropertyField`.
  2. Repaint 이벤트 끝에서 몇 번(10회 정도) 그린 뒤 `Texture2D.ReadPixels(new Rect(0, 0, 폭×ppp, 높이×ppp), 0, 0)`(`ppp` = `EditorGUIUtility.pixelsPerPoint`) → PNG를 scratchpad에 저장 → Read로 본다. 위아래 뒤집힘 없음.
  3. 창은 `ShowUtility()`로 열고, 저장한 뒤 닫는다. `EditorApplication.update`에서 `Repaint()`를 불러야 백그라운드에서도 그린다.
  - 유저의 선택·인스펙터를 건드리지 않고, Unity가 백그라운드·**최소화** 상태여도 찍힌다.
  - 보고 싶은 상태(목록·접기 펼침, 값)는 찍기 전에 `SerializedProperty.isExpanded`·값으로 맞춘다. 대상 에셋은 임시 폴더에 만든다.
  - 바꾼 코드가 그 화면에서 실제로 불리는지 먼저 본다. 전용 에디터가 드로어의 일부(정적 함수 등)만 쓰면 그 에디터로 그린 화면은 바뀐 `OnGUI`·`GetPropertyHeight`를 거치지 않는다 — 그때는 바뀐 함수를 부르는 경로(`EditorGUI.PropertyField` 등)로 그린다.
- **무엇을 보나:** 바꾼 칸이 기대한 모양(라벨·값·위젯)으로 나오는지, 겹침·잘림·빈 공간(높이 계산과 그리기 불일치), 접었을 때 요약 줄.
- **안 되는 것(시도해 확인함):**
  - 유저 인스펙터에 대상을 선택시켜 찍기 — Unity가 백그라운드면 인스펙터가 새 선택을 그리지 않아 빈 화면이고, 유저 선택도 바뀐다.
  - 내부 `GUIView.GrabPixels`(창의 `m_Parent`) — 빈 배경만 나온다.
  - Win32 `PrintWindow`(Unity 창만 읽음) — Unity 전체 화면은 찍히지만 최소화되면 못 찍고, 위처럼 인스펙터가 비어 있다.
  - `InternalEditorUtility.ReadScreenPixel` — 모니터 화면을 그대로 읽어 Unity를 가린 유저의 다른 창이 찍힌다(찍힌 파일은 바로 지움).
- **못 보는 것:** 클릭해야 뜨는 팝업(태그 피커·드롭다운 등)의 내용은 이 방법으로 확인하지 않았다.
- **끝나면:** 캡처 창을 닫고, 임시 스크립트·에셋은 디스크에서 지운 뒤 `AssetDatabase.Refresh()`(MCP에선 `DeleteAsset`이 거부됨 → [dev-tools.md](../../dev/dev-tools.md) 'MCP에서 막히거나 조용히 틀리는 것').

---

### `Unity_RunCommand` 제약

- `System.Reflection` 사용(using·정규화 이름 모두)을 막는다.
- `internal` 타입은 이름으로 쓸 수 없다(CS0122). 공개 기반 타입으로 찾아(`Resources.FindObjectsOfTypeAll<EditorWindow>()` 뒤 `GetType().FullName`으로 가림) 필드는 `SerializedObject`로 읽고 쓴다. 새 인스턴스는 `ScriptableObject.CreateInstance(찾은 인스턴스.GetType())`.
- 도메인 다시 로드를 사이에 둔 확인: 한 명령에서 `EditorUtility.RequestScriptReload()`를 부르고, 이어 볼 인스턴스 ID는 `SessionState`에 남겨 다음 명령에서 읽는다(명령의 static 상태는 사라진다). 다시 로드가 실제로 일어났는지는 Editor.log의 `Reloading assemblies due to reload request`로 확인한다.
- 명령 전체를 자기 Undo 그룹(이름 = 명령 제목)으로 감싼다 — 명령 안에서 `Undo.GetCurrentGroupName()`으로 "맨 위가 내 기록인지" 가릴 수 없다. 검사가 남긴 기록만 되돌리려면 `Undo.IncrementCurrentGroup()` → `GetCurrentGroup()`으로 그룹 번호를 잡고 `Undo.RevertAllDownToGroup(번호)`로 그 뒤 기록만 되돌린다(`PerformUndo`는 맨 위 그룹을 되돌린다). 이 방식은 `Undo.undoRedoPerformed`를 부르지 않는다.
- `EditorApplication.delayCall`에 건 작업은 Unity가 백그라운드면 실행되지 않는다 — 명령 밖 실행이 필요하면 다른 방법을 찾는다.
- GC 할당 측정: `GC.GetAllocatedBytesForCurrentThread()`는 0만 돌려준다. `GC.GetTotalMemory(false)` 차이로 잰다.
- Cinemachine 타입을 못 쓴다(`using Cinemachine`을 `Unity.Cinemachine`으로 바꾸고 참조도 없음). 읽기는 `SerializedObject`로, 만들기는 메뉴 항목을 단 임시 에디터 스크립트를 `ExecuteMenuItem`으로 부른 뒤 지운다.
