# 에디터 드로어 구현 가이드

> Unity 커스텀 인스펙터/PropertyDrawer를 만들 때의 실전 규칙. 에디터 툴링 정리에서
> 실제로 터진 버그와 거기서 정착시킨 재사용 유틸을 근거로 한다. **에디터 GUI 코드(PropertyDrawer·CustomEditor·EditorWindow)를 새로 짜거나 고치기 전에 이 문서를 먼저 본다.**
> (범위 확장: "새 드로어"로만 적혀 있어 기존 EditorWindow를 고칠 때 이 문서를 안 읽었고, 배열 인덱스 경로를 상태 키로 쓰는 안티패턴을 다시 밟았다.)
> 상위 규약(설계 원칙·범용/전용 분리)은 [`HARNESS.md`](HARNESS.md)(코드 작성 규약) 참고. 스타일은 [`../../dev/CODE_CONVENTION.md`](../../../dev/CODE_CONVENTION.md).

---

## 0. 원칙 — 그리디하게 구현하지 않는다

- 에디터 구현에서 중요한 것은 당장 그려지게 만드는 것이 아니라 **유지보수성과 디자인**이다. 눈앞의 요구만 채우는 그리디한 구현을 하지 않고, 깔끔하게 구현한다.
- 각자의 책임은 다하되 너무 분리하지 않는다 — 파일이 쪼개져 유지보수가 나빠지지 않게.

---

## 1. 먼저 재사용할 것 (있으면 새로 만들지 않는다)

공용 에디터 헬퍼는 **`Assets/Scripts/Core/Common/Editor/`** 에 있다(런타임 참조가 필요한 속성만 `Editor` 폴더 밖 `Core.Common`에). 아래로 되는 일은 직접 배선하지 않는다.

| 유틸 | 용도 |
|---|---|
| `TypeChoiceList.Create(...)` | 타입 선택 팝업이 달린 다형 리스트를 `ReorderableList`로 통째 생성. 삽입·Update/Apply·빈 상태 팝업까지 처리. 호출부는 (1)후보 타입 (2)`onAdd(element,type)`만 준다. |
| `EditorTypeUtility.GetConcreteSubclasses(baseType)` / `GetFilteredSubclasses(baseType, filter)` | 고를 수 있는(public·non-abstract·non-generic·무인자 생성자) 구체 서브클래스를 이름순으로(캐시). `Filtered`는 `SubclassFilterAttribute` 조건을 적용(null이면 앞과 같음). 테스트용 하위 클래스는 private 중첩으로 두면 선택지에 안 뜬다. |
| `EditorTypeUtility.FindScript(type)` | 타입 → 소스 `MonoScript`(파일명=클래스명 관례로 검색, 캐시). ping/open·아이콘 표시용. |
| `Core.Common.SubclassOf<TBase>` + `SubclassOfDrawer` | 타입 참조(인스턴스 없음)를 특정 베이스의 서브클래스 선택 UI로. **자동 경로**: 필드를 `SubclassOf<Base>`로 두면 끝(베이스는 제네릭 인자에서 읽음). 런타임은 `.Type`으로 해석된 타입을 쓴다. UI는 선택된 타입의 스크립트를 오브젝트 필드처럼 표시(단일클릭 ping / 더블클릭 open) + 우측 검색 팝업. |
| `SerializeReferenceSelectorDrawer` + `Core.Common.SerializeReferenceSelectorAttribute` | `[SerializeReference]` 필드에 `[SerializeReferenceSelector(typeof(Base))]` — 서브클래스를 골라 인스턴스를 넣고 그 필드까지 그린다. 직접 경로는 `SerializeReferenceSelectorDrawer.DrawSelector`(필터를 받음). |
| `Core.Common.SubclassFilterAttribute` | 위 두 선택기의 후보 조건(에디터 전용) — `AllowAbstract`(SerializeReference는 무시)·`IncludeBaseType`·`MustImplement`·`AllowedTypes`·`DisallowedTypes`(하위까지)·`ExcludedTypes`(그 타입만). 필드에 함께 붙이면 드로어가 `fieldInfo`로 읽는다. 상황별 제외(리스트 중복 등)는 전용 드로어가 `Clone()`이나 새 인스턴스에 `ExcludedTypes`를 채워 `DrawSelector`에 넘긴다. 거르는 판단은 `EditorTypeUtility.GetFilteredSubclasses` 한 곳에서만 한다. |
| `SubclassOfDrawer.DrawSelector / CollectArrayTypes / CollectSiblingTypes` | **직접 경로** 재사용 조각. 중복 제외 등 정책이 필요한 전용 드로어가 제외 타입을 모아(`CollectSiblingTypes`/`CollectArrayTypes`) 필터의 `ExcludedTypes`에 넣고 `DrawSelector`에 넘겨 조립한다. `SubclassOf`의 AQN 문자열 프로퍼티는 `SubclassOfDrawer.GetTypeNameProperty`로 꺼낸다. |
| `SubclassAdvancedDropdown` | 검색 가능한 네이티브 타입 선택 팝업(Add Component 창과 동일). 두 선택기 드로어·`TypeChoiceList`가 내부적으로 사용. 트리 형태 — 클래스에 `Core.Common.SubclassMenuAttribute("폴더/하위폴더")`를 붙이면 그 폴더에, 안 붙이면 `Default` 폴더에 놓인다(항목 이름은 항상 클래스 이름). |
| `AdvancedDropdownSearch` | `AdvancedDropdown` 검색 동작 조정 — 검색 후보(`SetSearchableItems`, 구분선 제외·검색용 항목 바꾸기·추가 항목)·일치 판정과 결과 순서(`SetSearchOrder`)·선택 위치(`SelectSearchResult`). 공개 API가 없어 Unity 내부를 리플렉션으로 쓰고, 실패하면 Unity 기본 검색으로 돌아간다. 새 `AdvancedDropdown`을 만들면 최소한 `SetSearchableItems(this, root, null)`로 구분선 버그를 막는다. |
| `DataValidationStatusBox` | 인스펙터에 대상(`Core.Common.IDataValidatable`)의 데이터 검증 결과를 오류·경고 상자로 그린다(문제 없으면 안 그림). 인스펙터가 필드로 하나 들고 `OnInspectorGUI` 맨 위에서 `Draw(target, target.name)` — Layout마다 다시 검사한다. 검사 규칙은 데이터 타입의 `IsDataValid`에 두고, 인스펙터에서 경고 조건을 따로 판정하지 않는다. |
| `DataValidationMenu` | `Tools/Ability System/Validate Data Assets` — `IDataValidatable`을 구현한 ScriptableObject 에셋 전부를 검사해 문제를 콘솔에 남긴다(에셋 context). 새 데이터 타입은 인터페이스만 구현하면 들어온다. |
| `EditorDrawUtility` | Foldout Rect/볼드 스타일·보이는 직계 자식 목록(`GetVisibleChildren`) 등 반복 GUI 헬퍼. |
| `FoldoutRows` | 접기 제목 + 들여쓴 필드 행 묶음(접으면 요약 한 줄). 드로어는 제목·행 목록·요약만 정하고 높이·그리기는 같은 행 목록으로 맡긴다. |
| `Core.Common.IndentAttribute` + `IndentDrawer` | `[Indent(칸 수)]` — 기본 그리기 필드를 그 칸만큼 들여 그린다(`[Header]` 묶음 아래 필드를 제목보다 한 칸 들일 때). 목록 필드엔 목록째 걸리고, `[ConditionalShow]` 등 다른 속성 드로어와 체인으로 함께 동작한다. 들여쓰려고 필드를 Editor에서 직접 그리지 않는다. |
| `Core.Common.ConditionalShowAttribute` + `ConditionalShowDrawer` | `[ConditionalShow(nameof(_field), …)]` — 같은 클래스(struct)의 다른 필드 값에 따라 필드를 보이거나 숨긴다. bool·enum 동등, `ConditionalOp`(NotEqual·Greater 등)로 enum·int·float 비교. 여러 개 붙이면 AND, 목록 필드엔 목록째 걸린다. 표시 조건을 드로어 분기로 다시 짜지 않는다. |
| `Core.Common.InspectorLabelAttribute` + `InspectorLabelDrawer` | `[InspectorLabel("글")]` — 라벨을 필드 이름 대신 그 글로 그린다(단위 표기·짧은 이름). 툴팁은 필드 `[Tooltip]` 그대로. 라벨만 바꾸려고 드로어를 만들지 않는다. |
| `Core.Common.SectionHeaderAttribute` + `SectionHeaderDrawer` | `[SectionHeader("제목")]` — 필드 위에 묶음 제목을 그린다. `[Header]`와 달리 필드의 일부라 `[ConditionalShow]`로 숨으면 제목도 함께 숨는다. `[ConditionalShow]`보다 뒤, `[Indent]`보다 앞에 붙인다. |

---

## 2. DON'T — 실제로 터진 안티패턴

### ❌ abstract를 타깃하는 `CustomEditor`에서 `editorForChildClasses` 누락
`[CustomEditor(typeof(BaseSO))]`만 쓰면 그 에디터는 **정확히 그 타입에만** 붙는다. 베이스가 abstract이고
실제 에셋이 서브클래스면(예: `ItemData` → `EquipItem`/`ConsumeItem`) 커스텀 에디터가 적용되지 않고
기본 인스펙터로 떨어진다 → `[SerializeReference]` 리스트의 `+`가 타입 팝업 없이 null만 추가.
```csharp
[CustomEditor(typeof(ItemData), editorForChildClasses: true)]   // abstract면 반드시
```

### ❌ 배열 인덱스 propertyPath를 상태 캐시 키로 사용
`something.Array.data[i]` 경로는 **요소의 안정적 정체성이 아니다.** Add/Remove로 요소가 밀리면 같은
경로가 다른 요소를 가리킨다. "이 경로는 이미 sync했다"를 이걸로 캐싱하면 stale → 잘못된 스킵.
(AttributeSet 드로어에서 Attributes 필드가 간헐적으로 안 그려지던 원인.)
> 동기화는 **인덱스 캐시 대신 self-guard로 매번 호출**한다: 불일치가 있을 때만 배열을 변형하고 이미
> 맞으면 no-op이 되게 짜면, 매 OnGUI 호출해도 안전하고 값싸다.

### ❌ 타입만 다른 드로어 서브클래스를 N개 생성
피커 대상 타입이 다를 뿐인 드로어를 타입마다 만들지 않는다. **속성이 `Type`을 들고**(=
`SerializeReferenceSelectorAttribute(Type)`), 드로어는 하나로 두고 `[CustomPropertyDrawer(..., useForChildren: true)]`로
자식 별칭 속성까지 처리한다. `PropertyDrawer`는 `attribute` 필드로 자기 속성 인스턴스를 읽을 수 있다. 제네릭 래퍼 타입이면 `[CustomPropertyDrawer(typeof(Foo<>))]` 하나로 두고 `fieldInfo`의 제네릭 인자에서 베이스를 읽는다(`SubclassOfDrawer`).

### ❌ 범용 드로어에 특정 사용처 정책을 심기
범용 드로어에 "이 데이터는 중복 금지" 같은 특정 정책 플래그(`uniqueInList` 등)를 넣지 않는다. 범용은
**결과(필터의 `ExcludedTypes`)를 인자로 받아 그리기만** 하고, "무엇을 제외/필터할지"는 그 데이터의 **전용 드로어**가
조립한다. (한 번 `uniqueInList` 플래그로 넣었다가, 특수 요구임을 인지하고 `DrawSelector`(제외 목록) + 전용
드로어 조립으로 되돌렸다.)

### ❌ `GUI.Button` + `clickCount`로 더블클릭 감지
`GUI.Button`은 **MouseUp에 발동**하는데 그 시점 `Event.current.clickCount`가 더블클릭을 신뢰성 있게 담지
못한다(단일 ping은 되는데 더블 open은 놓침). **`EventType.MouseDown` 이벤트에서 직접** `clickCount`를 보고
`Event.current.Use()`로 소비한다.

### ❌ 필요 없는 범용화(좁은 스코프를 미리 일반화)
실제 유스케이스가 요구하지 않는 확장은 과설계다. 예: "리스트 내 중복 제외"를 "리스트 외부"까지 일반화하려다
실제론 자기 배열 스코프면 충분했던 경우 — 범용 훅(필터의 `ExcludedTypes`)만 열어두고 전용 케이스는 전용 드로어에서
조립한다. 스코프·정책이 갈리면 먼저 확인한다([코드 작성 규약](HARNESS.md) '설계 원칙').

### ❌ 직렬화 필드 rename 시 데이터 유실 방치
필드 이름이 곧 직렬화 키다. 이름을 바꾸면 기존 에셋에 저장된 값의 매핑이 끊긴다.
값을 지켜야 하면 `[FormerlySerializedAs("이전이름")]`을 붙이고, 지켜야 할 값이 없으면(초기 개발) 유실을
**명시적으로 인지**하고 넘어간다.

### ❌ 자식을 재거나 그린 뒤에 `label`을 읽기
`OnGUI`·`GetPropertyHeight`가 받는 `label`(GUIContent)은 Unity가 돌려쓰는 객체다. 자식에 `GetPropertyHeight`·`PropertyField`를
부르면 그 안에서 같은 객체가 자식 이름으로 바뀐다. `label.text`는 **`OnGUI` 첫 줄에서 문자열로 받아 두고**, 자식 호출 뒤에는 읽지 않는다.
(magnitude 드로어 제목을 필드 라벨로 바꿀 때 높이 계산 뒤에 읽어, 펼친 Modifier 상자 제목이 마지막 자식 이름 "Set By Caller Magnitude"로
나왔다 — 접힌 상태에선 자식을 재지 않아 안 보임.)

---

## 3. DO — 기본기

- **라벨·툴팁은 필드 Attribute에 두고 드로어는 읽기만 한다.** 설명은 `[Tooltip]`, 라벨은 필드 이름(`property.displayName`)에서 오게 하고, 드로어에 `new GUIContent("…", "설명")`을 하드코딩하지 않는다(단위 표기처럼 라벨만 바꿀 땐 `new GUIContent("Period (s)", prop.tooltip)`). 라벨·툴팁을 바꾸려고 타입별 전용 드로어를 만들지 않는다 — 전용 드로어는 그리기 방식 자체가 다를 때만.
- **공용 헬퍼는 `Core/Common/Editor/`에**, 그중 런타임에서 참조해야 하는 것(속성 등)은 **`Editor` 폴더 밖**의
  런타임 어셈블리(예: `Core.Common`)에 둔다 — 드로잉 로직만 `Editor`에.
- **에디터 스크립트는 feature-local `Editor/` 폴더**에 둔다(대상 코드 옆, 서브시스템 레벨. 예:
  `Core/AbilitySystem/Attribute/Editor/`). 상단에 `Editor/` 트리를 따로 두지 않는다.
- **폴더 = 네임스페이스**를 지킨다(신설·이동 폴더는 네임스페이스도 맞춘다).
- **범용 드로어는 정책을 모른다.** 전용 드로어가 제외 타입 등 정책을 모아 필터에 담아 재사용 진입점(`DrawSelector`)에 넘긴다.
- **런타임/에디터 경계.** 런타임 직렬화 데이터(`[Serializable]` 값 클래스)는 부모·형제를 모른다(부모 참조 없음).
  형제·외부를 훑는 로직은 에디터의 `SerializedProperty`(`serializedObject`로 전체 트리 접근)에서 `propertyPath`를
  파싱해 한다(`CollectSiblingTypes` 참고).
- **메뉴/드롭다운 라벨은 `ObjectNames.NicifyVariableName`** 으로 통일.
- **콜백(GenericMenu·AdvancedDropdown) 안에서는 `SerializedProperty`를 재조회**한다(`serializedObject` +
  `propertyPath`). 콜백 시점에 원래 프로퍼티가 무효화될 수 있다.
- **만들거나 고친 GUI는 실제로 그려진 화면으로 확인한다** — 절차는 [unity-test-harness.md](../unity-test-harness.md) '에디터 GUI 확인'.
- **높이(`GetPropertyHeight`)와 그리기(`OnGUI`)의 소스를 일치**시킨다. 높이는 리플렉션 필드 수로,
  그리기는 배열로 계산하는 식으로 어긋나면 "공간은 잡히는데 내용은 빈" 증상이 난다.

---

## 4. 참고 — 정리로 생긴 자산
- 빌더: `TypeChoiceList` / 열거·스크립트 조회: `EditorTypeUtility`(`GetConcreteSubclasses`·`GetFilteredSubclasses`·`FindScript`)
- 데이터 검증 표시: `DataValidationStatusBox`(인스펙터) · `DataValidationMenu`(전체 검사)
- 타입 피커: `SubclassOf<T>`(+`SubclassOfDrawer`) · `SerializeReferenceSelectorDrawer`(+`SerializeReferenceSelectorAttribute`) · 후보 조건 `SubclassFilterAttribute` · 검색 팝업 `SubclassAdvancedDropdown` · 팝업 검색 조정 `AdvancedDropdownSearch`
- 재사용 진입점: `DrawSelector`(그리기) · `CollectArrayTypes`/`CollectSiblingTypes`(제외 수집 코어)
- 위치: 공용은 `Core/Common/Editor/`, 필드 속성은 `Core/Common/`
- 버그픽스 근거: item worklog · attribute worklog 항목.
