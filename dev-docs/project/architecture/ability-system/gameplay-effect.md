# AbilitySystem — GameplayEffect

수치 변경을 통과시키는 단일 채널. 상위 개요는 [overview](overview.md), 대상 수치는 [attribute](attribute.md), 라이브 재평가는 [aggregator](aggregator.md), 태그 연동은 [gameplay-tag](gameplay-tag.md).

> UE GAS의 GameplayEffect를 참고해 **필요한 축만 직접 구현** — UE 대비 채택/생략은 [overview §UE GAS 대비](overview.md#ue-gas-대비--채택생략).
> 이 문서는 **개념·방향** 중심이다. 필드·에셋 작성 절차 등 세부는 코드를 본다.

## 정의 ↔ 런타임 (Asset ↔ Spec)

- **`GameplayEffectAsset`(SO):** "무엇을·얼마나·어떻게" 바꿀지의 **불변 정의** — 타입·지속/주기, 스택 설정, Component 목록, Modifier 목록, Execution 목록, 메모용 설명.
- **`GameplayEffectSpec`(런타임):** 적용 시 Asset으로부터 만드는 인스턴스 — 레벨·컨텍스트·지속 시간·캡처값·계산된 magnitude·캡처 태그. 적용 경계에서 **대상별로 복제(Clone)**돼 대상 캡처값이 섞이지 않는다.
- **`ActiveGameplayEffect`:** 지속형 GE의 활성 상태(적용 시각·남은 시간·다음 주기 시각·억제 여부)를 들고 컨테이너에 등록. 핸들로 식별·해제.

**왜 나누나:** 하나의 Asset을 여러 대상이 공유하므로, 런타임 가변 상태(캡처값·타이머)는 Spec 쪽에 둬야 서로 간섭하지 않는다. Execution도 같은 이유로 '데이터(SO)'가 아니라 '로직(순수 클래스)'이며 무상태다.

## Modifier

한 Modifier는 **어트리뷰트 하나를 어떻게 바꿀지**의 최소 단위다 — 대상 어트리뷰트 + 연산 + magnitude + (선택) Source/Target 태그 조건.

### 정의 ↔ 런타임 슬롯

| | 타입 | 담는 것 |
|---|---|---|
| 정의 | `GameplayModifier` (Asset의 `Modifiers`) | 대상 `GameplayAttribute` · 연산 · `GameplayEffectModifierMagnitude` · Source/Target 태그 조건 |
| 런타임 | `GameplayModifierSpec` (`struct` 슬롯) | 평가된 `EvaluatedMagnitude` 하나 |

둘은 **같은 인덱스로 평행한 배열**이다(`Modifiers[i]` ↔ `Definition.Modifiers[i]`). 대상·연산은 불변 정의가 들고, 대상·캡처마다 달라지는 **계산된 수치**만 런타임 슬롯이 든다.

### magnitude 계산 (`GameplayEffectModifierMagnitude`)

GE Modifier와 Execution의 Calculation Modifier가 같은 구조체를 쓴다.

| 계산 방식 | 내용 | 상태 |
|---|---|---|
| `ScalableFloat` | `Value` × 커브 테이블 행(`CurveTable`)을 GE 레벨로 평가한 값, 행이 없으면 `Value` (UE: `FScalableFloat`) | ✅ |
| `AttributeBased` | `(capturedValue + PreMultiplyAdditive) * Coefficient + PostMultiplyAdditive` — 값을 어디서·어떻게 가져오는지는 → [capture](capture.md) | ✅ |
| `SetByCaller` | Spec에 태그 키로 넣은 값 (UE: `FSetByCallerFloat`). 키는 `DataTag`만 — UE의 `DataName`(이름 키)은 없다. 넣지 않은 태그는 에러 로그 + 0 | ✅ |
| `CustomCalculationClass` | 계산 클래스가 낸 값에 `(calculatedValue + PreMultiplyAdditive) * Coefficient + PostMultiplyAdditive`, `FinalLookupCurve`가 있으면 그 결과를 커브에 넣은 값 (UE: `FCustomCalculationBasedFloat`) — 아래 '계산 클래스' | ✅ |

#### 계산 클래스 (`GameplayModMagnitudeCalculation`, UE: `UGameplayModMagnitudeCalculation`)

- **선언:** 서브클래스가 생성자에서 캡처할 어트리뷰트를 `RelevantAttributesToCapture`에 넣고(Execution과 같은 베이스 — 아래 '계산 클래스 공통'), `CalculateBaseMagnitude(spec)`에서 `GetCapturedAttributeMagnitude`로 캡처값을 읽어 기본 값을 낸다. Spec은 이 캡처 정의를 다른 magnitude 캡처와 같이 등록하므로 snapshot/live·재계산이 AttributeBased와 같다 → [capture](capture.md).
- **저장·인스턴스:** GE에는 Execution처럼 타입 이름만 저장하고, 계산은 클래스당 하나뿐인 공유 인스턴스가 한다 — 아래 '계산 클래스 공통'.
- **오류:** 계산 클래스가 비었거나 해석할 수 없으면 계산 실패 → 0 + 경고(UE는 클래스가 있다고 가정).
- **조회 함수:** 서브클래스는 UE와 같은 이름의 protected 함수로 Spec을 읽는다 — `GetCapturedAttributeMagnitude`, `GetSetByCallerMagnitudeByTag`, `GetSource/Target{Aggregated,Actor,Spec}Tags`. 태그 조회는 읽기 전용 컨테이너(`IReadOnlyGameplayTagContainer`)를 돌려준다 → [gameplay-tag](gameplay-tag.md#4-컨테이너).
- **UE와 다른 점:** 외부 의존 재계산(`GetExternalModifierDependencyMulticast` — 어트리뷰트가 아닌 조건이 바뀌면 활성 GE를 다시 계산)이 없다. 재계산은 캡처한 어트리뷰트가 바뀔 때만 일어난다. 이름 키 SetByCaller 조회(`GetSetByCallerMagnitudeByName` — Spec에 이름 키가 없다)와 Blueprint 전용 `K2_GetCapturedAttributeMagnitude`도 없다.

magnitude는 **적용 시 Target 캡처 직후**와 **주기 실행마다** `CalculateModifierMagnitudes`가 채운다. 지속형에서 캡처 대상이 바뀌면 aggregator가 다시 계산한다 → [aggregator](aggregator.md). SetByCaller 값은 적용 전에 Spec에 넣고(`SetSetByCallerMagnitude`), 이미 걸린 GE는 ASC `UpdateActiveGameplayEffectSetByCallerMagnitude(s)`로 바꾸면 다시 계산한다.

### 연산 (`GameplayModifierOperation` 6종)

| 연산 | 값에 하는 것 |
|---|---|
| `AddBase` | 곱셈 전 합 |
| `MultiplyAdditive` | 배율 누산 `1 + Σ(m−1)` (1.5x + 1.5x = 2.0x) |
| `DivideAdditive` | 제수 누산 (분모에 같은 방식) |
| `MultiplyCompound` | 배율 곱산 `Π m` (1.5x · 1.5x = 2.25x) |
| `AddFinal` | 곱셈 후 합 |
| `Override` | 최종값 대체 |

결합 공식은 aggregator가 소유한다 → [aggregator](aggregator.md).

### 태그 조건

Modifier의 Source/Target 태그 조건(`GameplayTagRequirements` — Require·Ignore·Query)은 경로마다 판정 시점이 다르다(UE와 같음): Instant·Periodic은 실행할 때의 액터 태그로 그 modifier를 건너뛰고, 지속형은 조건째 aggregator에 들어가 평가 문맥으로 판정된다(CurrentValue는 빈 문맥) → [gameplay-tag](gameplay-tag.md).

## 값 변경의 두 경로 — BaseValue vs CurrentValue

- **영구 변경(BaseValue):** 데미지·힐 같은 소모. Base에 직접 적용돼 남는다.
- **일시 보정(CurrentValue):** 장비·버프 같은 지속 효과. Base는 두고 활성 mod를 모아 CurrentValue를 산출 → 해제하면 정확히 원복.

갈림의 축은 **타입이 아니라 `period`** 다 — 주기 실행은 매 주기가 작은 영구 변경이라 영구 경로에 묶인다.

| 타입 | `period` | 무엇이 바뀌나 | 해제 시 |
|---|---|---|---|
| Instant | — | BaseValue (영구) | 활성 목록에 없음 |
| Duration / Infinite | `> 0` | BaseValue (주기마다 영구) | 반영된 값은 남음 |
| Duration / Infinite | `0` | CurrentValue만 | 원복 |

## 적용 흐름

```mermaid
flowchart TD
    A["ApplyGameplayEffectSpec(spec)"] --> CA{"Component.CanApply<br/>(태그 요구 등)"}
    CA -->|거부| INV["Invalid Handle"]
    CA -->|통과| D["spec.Clone() → Target 태그 캡처 → Target 어트리뷰트 캡처 → magnitude"]
    D --> E{"GE type?"}
    E -->|Instant| F["ExecuteActiveEffectsFrom → OnApplied → 적용 알림<br/>→ Invalid Handle"]
    E -->|"Duration / Infinite"| S{"합칠 활성 GE?<br/>(스택 설정)"}
    S -->|있음| ST["스택 수 더하기(상한이면 overflow 처리)<br/>· 기존 GE의 Spec을 새 Spec으로 교체 · mod 다시 걸기<br/>→ 시간·주기 갱신 → 기존 Handle"]
    S -->|없음| G["활성 등록 · Handle 발급 · Component.OnActiveGameplayEffectAdded<br/>(false면 억제된 채 시작)"]
    G --> H["켜져 있으면 부여 태그 +1,<br/>period 0이면 aggregator에 mod 등록"]
    H --> I["OnApplied → 적용 알림 → (period > 0 · 적용 시 실행) 주기 1회"]
```

- **억제(inhibit):** 켜진 GE만 modifier·부여 태그를 건다. 꺼지면 거두고 주기 실행·magnitude 갱신을 건너뛴다. Target Tag Requirements Component가 소유 태그를 구독해 켜고 끈다.
- **알림 순서:** UE는 적용 시 주기 실행을 다음 틱으로 미뤄 부여 태그·OnApplied·적용 알림이 먼저다. 바로 실행하는 우리도 그 뒤에 둬 같은 순서를 보게 한다.

## Execute 경로 (영구 변경)

Instant/주기형이 타는 경로. Modifier와 Execution 출력을 BaseValue에 적용한다.

```mermaid
flowchart TD
    EX["ExecuteActiveEffectsFrom(spec)"] --> T["Target 태그 다시 읽기 → magnitude 다시 계산"]
    T --> M["foreach modifier (태그 조건 통과한 것)"]
    T --> R["RunExecutions(spec) — Execution마다 출력 수집"]
    M --> IM["InternalExecuteMod"]
    R --> IM
    IM --> PRE["Set.PreGameplayEffectExecute (수치 변경 · false면 버림)"]
    PRE --> AM["ApplyModToAttribute → ExecModOnBaseValue → SetAttributeBaseValue"]
    AM --> POST["Set.PostGameplayEffectExecute"]
```

**쓰기 경로 단일화:** Modifier와 Execution 출력이 같은 `InternalExecuteMod`를 거친다 — 경로별 지원 연산이 어긋나지 않고, Set 훅(클램프·meta attribute·사망 판정)이 한 곳에서 불린다. 값 변경 이벤트에는 원인(`GameplayEffectModCallbackData` — Spec·수치·대상)이 실린다.

## 수명 (Tick)

- 적용 시각(`StartWorldTime`)을 기록해, 프레임 도중에 걸린 GE도 적용 뒤 흐른 시간만 센다 — 그 프레임 시간까지 깎이지 않는다.
- 주기형은 다음 실행 시각(`NextPeriodWorldTime`)을, Duration은 끝 시각(`StartWorldTime + Duration`)을 정해 두고, Tick 때 주기는 **지금 시각이 그 시각을 넘으면** 실행하고(UE: `FTimerManager`), 만료는 그 시각을 넘었거나 1e-4 안이면 처리한다(UE: `CheckDuration`의 `IsNearlyZero`). 프레임이 길면 밀린 주기를 몰아 실행하고, 만료는 [스택 만료 정책](#스택)대로 처리한다. 만료로 GE가 사라질 때(통째로 제거, 마지막 스택) 다음 주기가 만료 시각과 겹치면 지우기 전에 한 번 실행한다(UE: `CheckForFinalPeriodicExec`, 꺼진 GE는 제외). Infinite는 수동 해제까지.
- 남은 시간은 `끝 시각 − 지금`.
- **누가 Tick하나:** `AbilitySystemTicker`가 PlayerLoop의 Update 단계 끝(모든 스크립트 `Update`·코루틴 뒤, `LateUpdate` 앞)에서 살아 있는 ASC를 등록 순서대로 Tick한다. ASC가 꺼져 있거나 GameObject가 비활성이어도 GE의 시간·주기 실행·만료는 흐른다. UE도 GE 타이머를 월드 TimerManager로 돌려 Actor·컴포넌트 Tick과 무관하고, TimerManager는 액터 Tick 그룹 뒤에 돈다.
  - 그래서 스크립트 `Update`에서 읽는 GE 상태는 지난 프레임 Tick 결과이고, `LateUpdate`에서 읽으면 이번 프레임 결과다. 적용·제거 API는 부르는 즉시 반영된다.
  - Tick 도중 콜백(주기 실행·값 변경 이벤트 구독자 등)이 같은 ASC에 GE를 걸거나 지워도 된다. Tick은 시작할 때의 목록을 돌며, 도중에 걸린 GE는 다음 Tick부터 처리하고 아직 처리하지 않은 채 지워진 GE는 건너뛴다. 만료는 처리 직전에 끝 시각을 다시 보므로, 같은 Tick의 앞선 콜백이 지속 시간을 갱신한 GE는 남는다.
  - 한 ASC의 Tick 중 콜백(제거·태그·값 변경 이벤트 구독자)이 예외를 던지면 기록하고 다음 ASC로 넘어간다.
- 시계는 컨테이너가 읽는 `Time.timeAsDouble`이라 `timeScale`을 따르고, 절대 시각(적용·다음 주기·끝 시각)은 double이다. UE GAS는 이 값들을 float로 두고 타이머 내부만 double로 잰다.

## 스택

| 설정 | 의미 |
|---|---|
| `StackingType` = None | 같은 GE를 다시 걸면 활성 GE가 하나 더 생긴다 |
| AggregateByTarget | 대상에 같은 GE가 있으면 합친다 |
| AggregateBySource | 같은 시전자 ASC가 건 같은 GE만 합친다 |
| `StackLimitCount` | 스택 수 상한. 0 이하면 상한 없음 |
| `StackDurationRefreshPolicy` | 합칠 때 지속 시간을 — 처음부터 다시 센다(RefreshOnSuccessfulApplication) / 그대로 둔다(NeverRefresh) / 남은 시간에 새 적용의 지속 시간을 더해 지금부터 다시 센다(ExtendDuration) |
| `StackPeriodResetPolicy` | 합칠 때 주기를 지금부터 다시 셀지(리셋하면 "적용 시 실행"도 다시) |
| `StackExpirationPolicy` | 지속 시간이 끝났을 때 — 통째로 제거(ClearEntireStack) / 스택 하나 빼고 지속 시간 다시 시작, 마지막 스택이면 제거(RemoveSingleStackAndRefreshDuration) / 제거 없이 지속 시간 다시 시작(RefreshDuration) |
| `OverflowEffects` · `DenyOverflowApplication` · `ClearStackOnOverflow` | 넘칠 때 대신 걸 GE, 그 적용을 거부할지, 거부하면서 스택을 통째로 지울지 |

- **합치기:** 새 GE를 만들지 않고 기존 GE에 스택 수를 더해 상한에서 자르고, **Spec은 새 적용의 것으로 바꾼다**(UE와 같음) — 레벨·컨텍스트·SetByCaller 값·magnitude가 새 적용 기준이 된다. 그다음 갱신 정책대로 시간·주기를 다시 센다. 부여 태그는 같은 GE라 그대로다.
- **스택 수만큼 쌓기:** modifier magnitude와 Execution 출력은 스택 수만큼 쌓아 건다 — 연산의 기준값(bias)을 뺀 몫에 스택 수를 곱하고(MultiplyCompound는 거듭제곱), Override는 그대로(UE `ComputeStackedModifierMagnitude`). GE의 `FactorInStackCount`를 끄면 modifier는 한 스택 값으로 걸리고, Execution은 출력에 `MarkStackCountHandledManually()`를 부르면 스택 수를 직접 반영한 것으로 보고 다시 쌓지 않는다.
- **스택 빼기:** 제거 API에 뺄 스택 수를 주면 스택만 빼고, 남는 스택이 없으면 GE를 제거한다. 스택 수가 바뀌면 GE 이벤트 `OnStackChanged`와 부여 태그 개수 변경 이벤트로 알린다.
- **넘침(overflow):** 합칠 때 스택이 상한에 차 있거나 넘치면 `OverflowEffects`를 걸고, 거부 설정이면 적용을 거부한다(Clear면 기존 스택도 지운다). UE 5.8처럼 새로 만들 때도 스택 수 0에서 넘침 처리를 거쳐, `OverflowEffects`가 첫 적용에도 걸린다.
  - 적용 중에 `OverflowEffects`가 그 GE를 지우면 Invalid 핸들을 돌려주고 적용 알림을 보내지 않는다. UE는 이때도 유효 핸들과 적용 알림을 보낸다(효과는 어느 쪽도 남지 않음).
- **지속 시간 연장(ExtendDuration):** Spec을 바꾸기 전에 남은 시간을 받아 두고, 새 적용의 지속 시간에 더한 값을 새 지속 시간으로 삼아 지금부터 센다. 거부된 적용은 늘리지 않는다. 만료 정책이 ClearEntireStack이 아니면 스택 하나가 만료될 때 늘어난 총 지속 시간으로 다시 시작한다 — UE처럼 막지 않고, [데이터 검증](#데이터-검증)이 경고로 알린다.

## Context · Spec 부가 정보

- **Context(`GameplayEffectContext`)** — Instigator(시전자 ASC)·EffectCauser·SourceObject, **피격 정보**(`AddHitResult`/`TryGetHitResult` — `RaycastHit` 하나). Execution이 맞은 위치·콜라이더를 읽을 수 있다.
- **대상별 복제** — 한 Spec을 여러 대상에 걸 땐 대상마다 `Clone()` + 컨텍스트 `Duplicate()` + `SetContext`로 피격 정보를 따로 담는다(UE TargetData 적용과 같은 이유 — 안 하면 공유 컨텍스트에 마지막 대상 정보가 남는다).
- **지속 시간** — GE의 `DurationMagnitude`(Modifier Magnitude — 레벨·SetByCaller·캡처)를 Spec이 만들 때(Source 캡처 뒤)와 적용할 때(Target 캡처 뒤) 계산해 `Duration`에 든다. 호출측은 적용 전에 `SetDuration(값, 잠금)`으로 바꿀 수 있고, 잠가야 적용 때 재계산이 덮지 않는다(예: 쿨다운을 공격속도로 나누기). 적용할 때 `MaxDurationMagnitude`(같은 방식, 0 이하면 제한 없음)에서 자른다 — 새로 만들 때와 합칠 때 모두. SetByCaller 값이 없으면 둘 다 경고 없이 1이다(UE와 같음). 걸린 GE의 레벨을 바꿔도 지속 시간은 다시 계산하지 않는다 — UE도 만료 타이머는 그대로다.

## Execution — 복합 계산 훅

단순 Modifier로 표현하기 어려운 계산(분기·클램프·다중 어트리뷰트, 예: `받는 피해 = Source 공격력 × 배율`)을 담는 **추상 클래스**. Asset은 계산 클래스 이름(AQN)만 저장하고, 실행은 클래스당 하나뿐인 공유 인스턴스가 한다 — 아래 '계산 클래스 공통'. Spec은 Execution 목록을 따로 들지 않고 실행·캡처 등록 때 GE 정의(`Definition.Executions`)에서 찾는다(UE와 같음). **Instant/주기형에서만 실행** — 지속형(period 0)의 상시 계산은 AttributeBased Modifier가 맡는다.

- **정의(`GameplayEffectExecutionDefinition`)** — 계산 클래스 + **Calculation Modifiers**(캡처 대상·연산·magnitude·태그 조건). Calculation Modifier의 대상은 그 클래스가 선언한 캡처 중에서 고르고, 실행 때 캡처 aggregator **사본**에 더해져 Execution이 읽는다(실제 값은 그대로).
- **캡처 선언** — 생성자에서 `RelevantAttributesToCapture`에 넣는다. Spec이 `GetAttributeCaptureDefinitions()`로 읽어 캡처 컨테이너에 등록한다 → [capture](capture.md).
- **`GameplayEffectExecutionParameters`**(입력) — `TargetAsc` · `SourceAsc` · `Spec`, `AttemptCalculateCapturedAttributeMagnitude(def, 평가 파라미터, out)` / `...BaseValue(def, out)`.
- **`GameplayEffectExecutionOutput`**(출력) — `AddOutputModifier(handle, magnitude, op)`. 출력은 일반 Modifier와 같은 `InternalExecuteMod` 경로를 탄다. Execution마다 끝나는 즉시 반영돼 뒤 Execution이 앞 결과를 본다.

```csharp
public sealed class DamageExecution : GameplayEffectExecution
{
    private static readonly GameplayEffectAttributeCaptureDefinition AttackDef =
        new(CharacterAttributeSet.AttackAttribute, AttributeCaptureSource.Source, true);

    public DamageExecution()
    {
        RelevantAttributesToCapture.Add(AttackDef);
    }

    public override void Execute(GameplayEffectExecutionParameters parameters, GameplayEffectExecutionOutput output)
    {
        if (!parameters.AttemptCalculateCapturedAttributeMagnitude(AttackDef, default, out float attack))
        {
            return;
        }

        output.AddOutputModifier(CharacterAttributeSet.HealthAttribute, -attack, GameplayModifierOperation.AddBase);
    }
}
```

> 캡처 조회는 실패 시 `false`+`0`이다 — 반환 bool을 확인하지 않으면 0이 계산에 샌다.

### 계산 클래스 공통 (`GameplayEffectCalculation`, UE: `UGameplayEffectCalculation`)

Execution과 magnitude 계산 클래스는 같은 베이스를 쓴다.

- **캡처 선언** — `RelevantAttributesToCapture`(생성자에서 채움)와 `GetAttributeCaptureDefinitions()`. Spec·에디터(Calculation Modifier 대상 후보)가 이것을 읽는다.
- **공유 인스턴스** — `GetDefaultObject<T>(type)`가 클래스마다 처음 찾을 때 하나 만들어 두고, 모든 GE·Spec·에디터가 그것을 같이 쓴다(UE: CDO). 그래서 서브클래스 필드에 적용 건마다 달라지는 값을 두지 않는다 — 그런 값은 Spec·실행 파라미터에서 읽는다.
- **타입 해석** — GE 정의는 계산 클래스를 `SubclassOf<T>`(AQN 문자열 + 해석한 타입, UE: `TSubclassOf`)로 들고, 역직렬화·생성 때 한 번 해석한다. 해석 실패 경고도 그때 한 번 남긴다. 추상 클래스도 해석은 되지만 공유 인스턴스를 만들 수 없어 계산하지 않는다. Execution은 계산 클래스가 빈칸이면 UE처럼 조용히 건너뛰고, 이름이 있는데 해석되지 않았거나 추상이면 Spec이 어느 GE의 몇 번째 Execution인지 경고한다.

## GE Component

GE의 부가 동작은 `[SerializeReference]` Component 목록으로 붙인다(UE 5.3+ 구조). Component는 GE 적용 흐름의 정해진 지점(`CanGameplayEffectApply`·`OnActiveGameplayEffectAdded`·`OnGameplayEffectExecuted`·`OnGameplayEffectApplied`·`OnGameplayEffectChanged`)에서 불린다(UE와 같은 이름).

| Component | 하는 일 | 상태 |
|---|---|---|
| Asset Tags | GE를 나타내는 태그(질의·Source 태그에 쓰임) | ✅ |
| Granted Tags(Target Tags) | 활성인 동안 대상에 붙는 태그 | ✅ |
| Target Tag Requirements | 적용·유지·제거의 태그 조건 | ✅ |
| Remove Other | 적용될 때 질의에 맞는 다른 GE 제거(자기는 모든 질의에서 제외) | ✅ |
| Chance to Apply · Additional Effects · Custom Can Apply | — | 🔜 |

상세는 → [gameplay-tag](gameplay-tag.md).

## 데이터 검증

잘못된 GE 설정을 에디터에서 알린다(UE `IsDataValid`). 알리기만 하고 저장·적용은 막지 않는다. 전부 에디터 전용(`#if UNITY_EDITOR`)이라 게임 빌드에는 들어가지 않는다.

- **구조:** 검사할 수 있는 데이터는 `IDataValidatable.IsDataValid(context, pathName)`을 구현한다. 각 타입은 자기 필드만 검사하고 안에 든 데이터에 넘긴다 — GE → Modifier·Execution·Component → magnitude → ScalableFloat·커브 행·어트리뷰트·클래스 참조·태그. 문제는 `DataValidationContext`에 오류·경고로 모이고, 메시지는 위치 경로(`GE.Modifiers[0].Attribute: …`)로 시작한다. 결과는 UE처럼 Invalid > Valid > NotValidated 순으로 합친다.
- **Component:** 기본 검사(같은 타입 둘 이상)를 하고, 하위 Component가 base를 부른 뒤 자기 규칙을 더한다.
- **표시:** GE 인스펙터 맨 위 상태 상자(오류·경고, 문제 없으면 없음 — 그릴 때마다 다시 검사)와 메뉴 `Tools/Ability System/Validate Data Assets`(`IDataValidatable` ScriptableObject 전부를 검사해 콘솔에 남김, 로그를 누르면 Project 창에서 에셋 강조).

| 검사 | 등급 | 출처 |
|---|---|---|
| 커브 테이블은 있는데 행 이름이 비었거나 테이블에 없음 | 오류 | UE |
| 커브 테이블 없이 행 이름만 있음(런타임은 Value만 씀) | 경고 | 이 프로젝트 |
| Component 목록의 빈 칸 | 경고 | UE |
| 같은 Component 타입 둘 이상 | 오류 | UE |
| Duration·스택에서 ExtendDuration + Expiration≠ClearEntireStack | 경고 | UE |
| Instant인데 Stacking Type이 None이 아님 | 경고 | UE |
| Instant인데 Target Tags 부여 태그 / Ongoing 태그 조건 | 오류 | UE |
| 주기형(Instant 아님·Period>0)인데 Remove Other | 오류 | UE |
| Modifier·캡처 어트리뷰트가 비었거나 Set 타입·필드를 못 찾음 | 오류 | 이 프로젝트 |
| MMC 클래스가 비었거나·못 찾거나·추상 / Execution 클래스를 못 찾거나 추상(비어 있는 것은 UE처럼 알리지 않음) | 오류 | 이 프로젝트 |
| GE 안 태그 자리(태그 조건·쿼리·SetByCaller 키·Component 태그)에 미등록 태그 | 오류 | 이 프로젝트 |

## 질의·이벤트

- **`GameplayEffectQuery`** — 태그 질의 4종(Owning·Effect·Source·Applied)·ModifyingAttribute·EffectSource·EffectDefinition + 무시 핸들·코드 델리게이트. ASC가 찾기·개수·남은 시간·끝나는 시각·레벨 변경·제거(`RemoveActiveEffectsWith…Tags`) API를 UE 이름으로 연다.
- **이벤트** — 어트리뷰트 값 변경(`GetGameplayAttributeValueChangeDelegate(handle).OnValueChange` — 값이 같아도), ASC `OnGameplayEffectAppliedToSelf` · `OnPeriodicGameplayEffectExecuteOnSelf` · `OnAnyGameplayEffectRemoved`, 활성 GE별 `OnEffectRemoved`.
- **조회** — `GetActiveGameplayEffects()`(읽기 전용, 열거 중 적용·제거 금지).

## 진입점 (Entry Points)

| 목적 | API | 위치 |
|---|---|---|
| 컨텍스트·Spec 생성 | `MakeEffectContext()` · `MakeOutgoingSpec(effect, ctx, level)` | `AbilitySystemComponent.cs` |
| GE 적용(자신/대상) | `ApplyGameplayEffectToSelf` · `ApplyGameplayEffectToTarget` · `ApplyGameplayEffectSpecToSelf/ToTarget` | 〃 |
| 해제 | `RemoveActiveGameplayEffect(handle)` · `RemoveActiveEffects(query)` · `RemoveActiveGameplayEffectBySourceEffect(effect, instigator)` | 〃 |
| 질의 | `GetActiveEffects(query)` · `GetActiveEffectsTimeRemaining(query)` 등 | 〃 |
| 코스트 확인 | `CanApplyAttributeModifiers(effect, level, context)` | 〃 |
| 억제 | `SetActiveGameplayEffectInhibit(handle, inhibit)` | 〃 |

`SpecHandle`은 두지 않는다 — Spec이 이미 class라 래퍼 이득이 없다. 실제 소유·수명·집계는 ASC가 아니라 `ActiveGameplayEffectsContainer`가 맡고 ASC는 얇은 위임 래퍼다.

## UE ↔ Unity 대응

| UE GAS | 이 프로젝트 | 대응 시 판단 / Unity 제약 |
|---|---|---|
| `UGameplayEffect` (정의) | `GameplayEffectAsset` (ScriptableObject) | 정의를 데이터 에셋으로. 런타임 타입과 구분하려 `Asset` 접미어 |
| `FGameplayEffectSpec` | `GameplayEffectSpec` (class) | 정의/런타임 분리 그대로. 대상별 복제는 명시적 `Clone()` |
| `FActiveGameplayEffect` | `ActiveGameplayEffect` | 적용 시각 기반 수명. UE의 GE별 타이머 대신 컨테이너 Tick 한 루프에서, 타이머처럼 예약 시각을 넘으면 실행·만료 |
| 월드 `FTimerManager`(GE 타이머를 돌리는 주체) | `AbilitySystemTicker` | PlayerLoop Update 단계 끝에서 모든 ASC를 Tick — ASC·GameObject 활성 여부와 무관 |
| `FGameplayModifierInfo` / `FGameplayEffectModifierMagnitude` | `GameplayModifier` / `GameplayEffectModifierMagnitude` | 연산 6종으로 축소 |
| `UGameplayEffectExecutionCalculation` + `FGameplayEffectExecutionDefinition` | `GameplayEffectExecution` + `GameplayEffectExecutionDefinition` | SO가 임의 클래스를 못 담아 AQN으로 저장. `PassedInTags`·Conditional GE·Transient 집계기 없음 |
| `UGameplayModMagnitudeCalculation` + `FCustomCalculationBasedFloat` | `GameplayModMagnitudeCalculation` + `CustomCalculationBasedFloat` | Execution처럼 AQN으로 저장. 외부 의존 재계산·이름 키 SetByCaller 조회·Blueprint 전용 함수·네트워크 권한 없음 |
| `UGameplayEffectComponent` | `GameplayEffectComponent` | 같은 훅 지점 |
| 스택(`StackingType`·상한·갱신·만료 정책·overflow·`bFactorInStackCount`) | 같음 | 같은 스택 수로 다시 걸려도(상한) 새 Spec magnitude로 modifier를 다시 건다(UE는 스택 수가 바뀔 때만 갱신). 적용 중 overflow가 그 GE를 지우면 Invalid |
| `FGameplayEffectQuery` | `GameplayEffectQuery` | 블루프린트 델리게이트·서버 권한 검사 없음 |
| `FGameplayEffectContext::AddHitResult` · `Duplicate` | 같음(`RaycastHit` 하나) | Origin·공유 포인터 없음 |
| `UGameplayEffect::DurationMagnitude` · `FGameplayEffectSpec::SetDuration` | `DurationMagnitude` · `SetDuration(값, 잠금)` | 지속 시간 어트리뷰트(Outgoing/Incoming Duration) 없음. 적용 때 확정한 값은 잠긴 Spec에도 넣는다(만료를 Spec 값으로 판정해서 — UE는 타이머에만 씀) |
| `UGameplayEffect::MaxDurationMagnitude` | `MaxDurationMagnitude` | 같음 — Modifier Magnitude, 적용 Spec으로 계산 |
| `RemoveActiveGameplayEffectBySourceEffect` | 같은 이름 | 파괴된 시전자를 넘기면 그 시전자가 건 것만 지운다(참조 비교). UE는 GC 시점에 따라 아무것도 안 지우거나 전부 지운다 — Unity `== null`이 파괴된 객체를 null로 보는 것도 피한다 |
| `UGameplayEffect::IsDataValid` · `EditorStatusText` | `IDataValidatable.IsDataValid` · 인스펙터 상태 상자 · 전체 검사 메뉴 | 에디터 전용. 저장·제출 때 자동 검사(Data Validation 플러그인)는 없고 인스펙터·메뉴로 본다. 어트리뷰트·계산 클래스·미등록 태그 검사를 더했다 — 문자열로 저장한 참조(AQN·필드 이름·태그 이름)가 코드·태그 목록 변경으로 끊기는 것을 알린다 |
| `FGameplayEffectSpecHandle` | (생략) | Spec이 이미 class |
| Gameplay Cue | (없음) | 🔜 |

> 원칙은 [overview](overview.md)의 "UE GAS의 선택적 이식" — 개념·방향을 따르되, UE 고유 제약(UObject·네트워크)에서 온 구현은 그 제약이 없으면 Unity 관용에 맞춰 다시 정한다.

## 미구현

| 항목 | 내용 |
|---|---|
| Gameplay Cue | GE 적용/해제 시 연출 트리거 |
| Execution 부가 | Transient 집계기 · `PassedInTags` · Conditional GE |
| 부가 Component | Chance to Apply · Additional Effects |
| 지속 시간 어트리뷰트 | 시전자·대상 어트리뷰트로 지속 시간을 늘리고 줄이는 것(UE Outgoing/Incoming Duration · `CalculateModifiedDuration`) |
