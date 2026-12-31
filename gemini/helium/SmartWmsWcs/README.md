# SmartWmsWcs

자동창고(AS/RS)의 **WMS(창고 관리)** 와 **WCS(스태커 크레인 제어)** 를 하나의 화면에서 시뮬레이션하는 Windows 데스크톱(WPF) 데모입니다.

입출고 오더를 만들면 정책에 따라 셀과 재고가 선정되고, 3대의 가상 크레인이 작업을 수행하는 과정을 2D 랙 화면에서 볼 수 있습니다. 실행 중에 정책을 바꿔 가며 이동 거리, 공차율, 처리량을 비교하는 것이 주된 용도입니다. 실제 설비(PLC 등)와는 통신하지 않습니다.

## 주요 기능

- **실시간 2D 모니터링**: 3개 동의 랙 셀 상태, 크레인 위치, 작업 큐, 이벤트 로그 표시
- **정책 실시간 전환**: 입고 4종, 출고 3종, 스케줄링 3종
- **시뮬레이션 제어**: 1x/2x/5x/10x 배속, 일시정지, 단계 실행(Step)
- **부하 생성**: 랜덤 오더 10건 일괄 생성, 주기적 자동 부하 테스트
- **예외 시나리오**: 이중입고·공출고·크레인 장애 주입 및 복구(재할당/취소/강제완료)
- **성능 비교**: 스케줄링 정책별 통계, 적재율 추이, 동별 적재율
- **상태 보존**: SQLite에 저장하고 재시작 시 미완료 작업을 이어서 진행

## 시작하기

### 요구 사항

- Windows
- .NET SDK 10.0 이상
- .NET 10 Desktop Runtime (.NET 10 SDK에 포함되어 있으며, 더 높은 버전의 SDK만 설치했다면 별도로 필요)

별도의 DB 서버는 필요하지 않습니다.

### 빌드 및 실행

저장소 루트에서 실행합니다.

```powershell
dotnet build SmartWmsWcs.sln
dotnet run --project src/SmartWmsWcs.Presentation
```

Visual Studio에서는 `SmartWmsWcs.sln`을 열고 `SmartWmsWcs.Presentation`을 시작 프로젝트로 지정합니다.

첫 실행 시 DB와 샘플 데이터가 자동으로 생성됩니다.

- 품목 12종 (A/B/C 등급별 4종)
- 셀 1,200개 (3동 × 좌/우 × 20 Bay × 10 Level), 이 중 3개는 점검/차단 상태
- 초기 재고 480건 (적재율 40%)
- 스태커 크레인 3대 (`SC-01` ~ `SC-03`, 동마다 1대)

### 데이터 위치와 초기화

실행 파일이 있는 폴더(예: `src/SmartWmsWcs.Presentation/bin/Debug/net10.0-windows/`) 아래에 생성됩니다.

| 경로 | 내용 |
|---|---|
| `data/smart_wms_wcs.db` | SQLite DB (WAL 모드) |
| `logs/wms_wcs_yyyyMMdd.log` | 일자별 이벤트 로그 |

처음 상태로 되돌리려면 앱을 종료한 뒤 `data` 폴더를 삭제하고 다시 실행합니다.

## 사용 방법

### 빠르게 둘러보기

1. 상단의 **+10 랜덤 오더**를 눌러 작업을 만들고 크레인의 움직임을 확인합니다.
2. **자동 부하 테스트**를 켜고 배속을 높입니다.
3. **스케줄링** 정책을 바꿔 가며 일정 시간씩 실행합니다.
4. **알고리즘 비교 / 통계 리포트** 탭에서 결과를 비교합니다.

### 화면 구성

| 탭 | 내용 |
|---|---|
| 실시간 모니터링 | 2D 랙(3동 동시보기/1동 확대), 크레인 상태, 셀 상세와 차단, 예외 주입·복구, 작업 큐, 이벤트 로그 |
| WMS 오더 / 재고 / 마스터 | 입출고 오더 생성(최대 50건 일괄), 재고 검색, 품목 조회, 오더 현황 |
| 알고리즘 비교 / 통계 리포트 | SC/DC/Aging 지표, 비교 차트, 적재율 추이, 동별 적재율 |

KPI와 정책·시뮬레이션 제어 바는 모든 탭의 상단에 표시됩니다.

### 예외 시나리오 테스트

1. 대상 동을 고르고 **이중입고 주입** 또는 **공출고 주입**을 누릅니다.
2. 예외는 즉시가 아니라 해당 동의 **다음 입고 작업(이중입고)** 또는 **다음 출고 작업(공출고)** 에서 발생합니다. 크레인이 정지하고 셀이 장애 상태가 됩니다.
3. 작업 큐에서 에러 작업을 선택하고 복구 방법을 고릅니다. 선택하지 않으면 목록의 첫 에러 작업이 대상입니다.

| 복구 | 동작 |
|---|---|
| 재할당 | 같은 동의 다른 빈 셀(입고) 또는 같은 SKU의 다른 재고(출고)로 작업을 계속합니다. 기존 셀은 차단됩니다. |
| 취소 | 작업과 오더를 취소하고 크레인을 대기 상태로 돌립니다. 기존 셀은 차단됩니다. |
| 강제완료 | 작업을 정상 완료된 것으로 처리하고 재고에 반영합니다. |

차단된 셀은 셀을 선택한 뒤 **점검/차단 토글**로 해제합니다. 크레인 카드의 **Fault 토글**은 예외 작업과 별개로 크레인을 즉시 정지시키거나 재가동합니다.

## 정책

### 입고 셀 선정

| 정책 | 선정 기준 |
|---|---|
| `Nearest` | 입고 포트에서 이동 시간이 가장 짧은 빈 셀 |
| `AbcClass` (기본) | A등급은 포트 인근 하단, B등급은 중간, C등급은 후방/상단 |
| `RandomUniform` | 동을 순환하며 동 내부에서는 무작위 |
| `LevelAisleBalance` | 적재율이 가장 낮은 동, 그다음 가장 낮은 층 |

### 출고 재고 선정

| 정책 | 선정 기준 |
|---|---|
| `Fifo` | 입고일이 가장 오래된 재고 |
| `Fefo` (기본) | 유통기한이 가장 임박한 재고 |
| `Nearest` | 크레인 → 셀 → 출고 포트 이동 시간의 합이 가장 짧은 재고 |

### 크레인 스케줄링

| 정책 | 동작 |
|---|---|
| `SingleCommand` | 우선순위, 생성 순으로 처리하고 작업마다 포트로 복귀 |
| `DualCommand` (기본) | 입고 직후 가장 가까운 출고 작업을 이어서 수행하여 공차 이동을 줄임 |
| `Aging` | 대기 시간, 우선순위, 이동 시간을 점수화하며 60초 이상 대기한 작업에 큰 가중치 부여 |

우선순위는 숫자가 작을수록 높습니다. 정책 변경은 이후 생성되는 오더(입고/출고 정책)와 이후 배정되는 작업(스케줄링 정책)부터 적용됩니다.

## 시뮬레이션 모델

크레인은 수평·수직으로 동시에 움직이며, 이동 시간은 두 축 중 오래 걸리는 쪽으로 결정됩니다(가감속은 고려하지 않음).

```text
T = max(|ΔX| / Vx, |ΔY| / Vy)
```

기본 작업 흐름은 다음과 같습니다.

```text
Idle → MovingToPick → Picking → MovingToPlace → Placing → Idle 또는 다음 작업
                                                        └→ MovingToHome (SingleCommand)
```

기본값은 [WarehouseConfig.cs](src/SmartWmsWcs.Domain/Entities/WarehouseConfig.cs)에 정의되어 있습니다.

| 항목 | 기본값 |
|---|---|
| 동 / Bay / Level / Depth | 3 / 20 / 10 / 1 |
| Bay 간격 / Level 간격 | 1.6 m / 1.5 m |
| 수평 속도 / 수직 속도 | 3.2 m/s / 1.2 m/s |
| 포크 적재 / 하역 시간 | 각 2.5초 |
| 입출고 포트 위치 | Bay 0, Level 1 |
| Aging 임계 시간 | 60초 |
| 초기 적재율 | 40% |

창고 규모, 크레인 속도, 초기 적재율은 DB를 처음 만들 때 저장되므로, 값을 바꾼 뒤 `data` 폴더를 삭제해야 반영됩니다.

셀 ID는 `동-방향-Bay-Level-Depth` 형식입니다. 예: `A01-L-05-03-1`은 1동 왼쪽 랙의 5번 Bay, 3층입니다.

## 아키텍처

```text
src/
├─ SmartWmsWcs.Domain          엔티티, 열거형, 인터페이스, 이동 모델 (외부 의존성 없음)
├─ SmartWmsWcs.Application     정책, WMS 서비스, WCS 시뮬레이션 엔진, 인메모리 상태
├─ SmartWmsWcs.Infrastructure  EF Core + SQLite 저장소, DB 초기화, 로그
└─ SmartWmsWcs.Presentation    WPF 화면, ViewModel(MVVM), DI 구성
```

Application과 Infrastructure는 각각 Domain에만 의존하고, Presentation이 전체를 조립합니다.

```text
MainWindow ─ MainViewModel ─┬─ WmsService ──────────┐
                            └─ WcsSimulationEngine ─┴─ WarehouseStateStore ─ IWmsRepository ─ SQLite
```

- `WmsService`가 셀 또는 재고를 예약하고 오더와 크레인 작업을 생성합니다.
- `WcsSimulationEngine`이 50ms 주기의 타이머로 크레인을 진행시키고, 완료 시 재고를 갱신합니다.
- 운영 상태는 `WarehouseStateStore`의 메모리에서 처리하고, DB에는 백그라운드로 저장합니다.

**기술 스택**: C# / .NET 10, WPF, CommunityToolkit.Mvvm 8.4, EF Core 10 (SQLite), Microsoft.Extensions.DependencyInjection

### DB 테이블

| 테이블 | 내용 |
|---|---|
| `TB_ITEM_MASTER` | 품목 마스터 |
| `TB_LOCATION` | 셀 좌표와 상태 |
| `TB_INVENTORY` | 현재고, LOT, 유통기한 |
| `TB_WMS_ORDER` | 입출고 오더 |
| `TB_WCS_TASK` | 크레인 작업과 실행 실적 |
| `TB_CRANE_STATUS` | 크레인 상태와 누적 지표 |
| `TB_EVENT_LOG` | 이벤트, 알람, 정책 변경 로그 |

### 새 정책 추가

1. [DomainEnums.cs](src/SmartWmsWcs.Domain/Enums/DomainEnums.cs)의 해당 정책 열거형에 값을 추가합니다.
2. [Policies](src/SmartWmsWcs.Application/Policies/) 폴더에 `IPutawayPolicy`, `IPickingPolicy`, `ISchedulingPolicy` 중 하나를 구현합니다.
3. 입고/출고 정책은 `WmsService`, 스케줄링 정책은 `WcsSimulationEngine`의 생성자에 있는 정책 사전에 등록합니다.

화면의 선택 목록에는 자동으로 나타납니다. 단, 새 스케줄링 정책의 통계는 `WarehouseStateStore.RecordTaskCompletionMetrics`를 수정하지 않으면 Aging으로 집계됩니다.

## 알려진 제약

- 화면이 3동 × 20 Bay × 10 Level로 고정되어 있어, 창고 규모를 바꾸려면 `WarehouseConfig`와 함께 UI 코드도 수정해야 합니다.
- 출고 오더 하나는 셀 하나의 재고만 사용합니다. 요청 수량이 더 많으면 해당 셀의 수량으로 줄어듭니다.
- 셀 허용 중량과 안전재고는 저장만 되고, 셀 선정이나 알림에는 사용되지 않습니다.
- 품목 마스터는 화면에서 조회만 가능합니다.
- Aging의 대기 시간은 배속과 무관하게 실제 시간으로 계산됩니다.
- DB 저장은 백그라운드로 처리되고 실패해도 표시되지 않으므로, 강제 종료 시 마지막 변경이 유실될 수 있습니다.
- DB 마이그레이션이 없습니다. 스키마를 변경하면 `data` 폴더를 삭제하고 다시 생성해야 합니다.
- 자동화된 테스트가 없습니다.
