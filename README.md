# 자동창고(AS/RS) WMS·WCS 데모

스태커 크레인 자동창고의 입출고를 PC 한 대에서 시뮬레이션하는 Windows 데스크톱 프로그램입니다.
같은 [아이디어](claude_code/1.아이디어.md)에서 출발해 Claude Code와 Gemini로 각각 프롬프트를 작성하고 구현한 **두 개의 독립된 프로그램**이 들어 있습니다.

> **시뮬레이션 전용입니다.** 실제 설비 제어나 안전 기능으로 사용하지 마세요.

| | AsrsDemo | SmartWmsWcs |
|---|---|---|
| 폴더 | [claude_code/opus56](claude_code/opus56) | [gemini/helium/SmartWmsWcs](gemini/helium/SmartWmsWcs) |
| 제작 도구 | Claude Code | Gemini |
| 상세 문서 | [claude_code/README.md](claude_code/README.md) | 이 문서의 [SmartWmsWcs](#smartwmswcs-gemini) |

**용어**: WMS는 오더·재고·보관 위치를 관리하고, WCS는 그 지시를 받아 크레인을 제어합니다. 이 문서에서 동은 크레인 한 대가 다니는 통로, 칸은 가로 위치, 층은 세로 위치, 셀은 파렛트 하나가 들어가는 자리입니다.

## 화면

**AsrsDemo**: 크레인 모니터링

![AsrsDemo 크레인 모니터링 화면](<claude_code/스크린샷 2026-12-31 221939.png>)

**SmartWmsWcs**: 실시간 모니터링

![SmartWmsWcs 실시간 모니터링 화면](<gemini/스크린샷 2026-12-31 164638.png>)

## 실행

필요한 것: Windows 10 버전 2004(빌드 19041) 이상, .NET SDK 10 이상, .NET 10 데스크톱 런타임

저장소 루트에서 실행합니다. DB는 처음 실행할 때 초기 데이터와 함께 자동으로 만들어집니다.

```powershell
# AsrsDemo
dotnet run --project claude_code/opus56/src/AsrsDemo.App

# SmartWmsWcs
dotnet run --project gemini/helium/SmartWmsWcs/src/SmartWmsWcs.Presentation
```

## 두 구현 비교

| 항목 | AsrsDemo | SmartWmsWcs |
|---|---|---|
| 기본 창고 | 3동 × 한쪽 랙 × 20칸 × 10층 = 600셀 | 3동 × 양쪽 랙 × 20칸 × 10층 = 1,200셀 |
| 초기 데이터 | 품목 30종, 적재율 60% | 품목 12종, 적재율 40% |
| 화면 | 메뉴로 이동하는 15개 화면 | 한 창에 탭 3개 |
| 입고 정책 | 가중치 점수, 최단 거리, 동 부하 균형, ABC 구역 | 최단 거리, ABC 등급, 균등 분산, 동·층 균형 |
| 출고 정책 | 선입선출, 유통기한 우선, 후입선출, 최단 거리, 로트 지정 | 선입선출, 유통기한 우선, 최단 거리 |
| 크레인 작업 순서 | 우선순위 + 대기시간, 복합 동작 켜기/끄기 | 단일 동작, 복합 동작, 대기시간 가중 중 선택 |
| 이동 모델 | 가속·감속을 반영한 속도 곡선 | 등속 |
| 배속 | ×1, ×5, ×20, 일시정지 | 1x, 2x, 5x, 10x, 일시정지, 한 단계 실행 |
| WMS ↔ WCS 연결 | DB 인터페이스 테이블의 메시지 | 메모리의 공유 상태 |
| 이상 상황 | 이중입고, 공출고, 포크 이상, 과중량, 통신 끊김, 비상정지 | 이중입고, 공출고, 크레인 장애 |
| 정책 비교 | 같은 재고와 오더로 정책별 별도 실행 | 운영 중 쌓인 작업 순서 정책별 실적 |
| 설정 변경 | 설정 화면 | 정책과 배속은 화면, 창고·크레인 사양은 코드 |
| DB 생성 | EF Core 마이그레이션 | `EnsureCreated` |
| 자동 테스트 | xUnit 268개 | 없음 |

복합 동작은 입고를 마친 크레인이 빈 채로 돌아오지 않고 이어서 출고까지 하는 방식입니다.

공통 기술: C#, .NET 10, WPF, MVVM(CommunityToolkit.Mvvm), EF Core, SQLite(WAL 모드)

## AsrsDemo (Claude Code)

WMS와 WCS를 분리하고 오더 등록부터 재고 반영, 이상 복구까지 다루는 구현입니다. 추가로 WPF-UI, ScottPlot, Serilog, .NET Generic Host를 사용합니다.

```mermaid
flowchart LR
  App[WPF 화면] --> WMS
  App --> WCS
  WMS -- "작업 지시" --> IF[(인터페이스 테이블)]
  IF --> WCS
  WCS -- "완료·이상 보고" --> IF
  IF --> WMS
  WCS -- "ICraneDriver" --> Sim[가상 크레인]
```

처음 볼 때는 **데모 제어**에서 `S1 기본 입출고`를 실행한 뒤 **크레인 모니터링**에서 움직임을 확인하세요.

시연 순서, 전체 화면, 정책, 이상 코드, KPI 계산식은 [상세 README](claude_code/README.md)에 있습니다. 그 문서의 명령은 `claude_code/opus56` 폴더에서 실행합니다.

## SmartWmsWcs (Gemini)

한 창에서 KPI, 랙, 크레인, 작업 큐, 로그를 함께 보는 구현입니다.

| 탭 | 내용 |
|---|---|
| 실시간 모니터링 | 동별 랙과 크레인, 셀 상세와 차단, 장애·예외 주입과 복구, 작업 큐, 이벤트 로그 |
| WMS 오더 / 재고 / 마스터 | 입출고 오더 생성, 재고 검색, 품목과 오더 조회 |
| 알고리즘 비교 / 통계 리포트 | 작업 순서 정책별 실적, 동별 적재율 |

### 사용 순서

1. 위쪽에서 입고·출고·스케줄링 정책과 배속을 고릅니다.
2. `+10 랜덤 오더`를 누르거나 `자동 부하 테스트`를 켜면 크레인이 움직입니다.
3. 대상 동을 고르고 `이중입고 주입` 또는 `공출고 주입`을 누르면, 그 동의 다음 입고 또는 출고 작업에서 예외가 발생합니다.
4. `재할당`, `취소`, `강제완료` 중 하나로 복구합니다.
5. 스케줄링 정책을 바꿔 가며 실행한 뒤 통계 탭에서 비교합니다. 정책마다 처리한 오더가 다르므로 참고용으로 보세요.

### 구조

```
src/
  SmartWmsWcs.Domain          엔터티, 열거형, 정책 인터페이스, 이동시간 계산
  SmartWmsWcs.Application     WMS 서비스, WCS 시뮬레이션 엔진, 정책 구현
  SmartWmsWcs.Infrastructure  EF Core, SQLite, 초기 데이터, 이벤트 로그
  SmartWmsWcs.Presentation    WPF 화면, ViewModel, 랙·차트 컨트롤
```

운영 상태는 메모리(`WarehouseStateStore`)에 두고 변경 내용을 백그라운드로 SQLite에 저장합니다. 다시 실행하면 저장된 재고와 끝나지 않은 작업을 불러옵니다.

창고 크기, 크레인 속도, 초기 적재율의 기본값은 [WarehouseConfig.cs](gemini/helium/SmartWmsWcs/src/SmartWmsWcs.Domain/Entities/WarehouseConfig.cs)에 있습니다. 창고 크기나 적재율을 바꾼 뒤에는 DB를 지워야 반영됩니다. 화면은 3동 기준으로 만들어져 있어 동 수를 바꾸려면 화면 코드도 고쳐야 합니다.

## 데이터 위치와 초기화

| | DB 위치 | 처음 상태로 되돌리기 |
|---|---|---|
| AsrsDemo | `%LOCALAPPDATA%\AsrsDemo\asrs.db` | 데모 제어 → 데이터 초기화 |
| SmartWmsWcs | 실행 파일 폴더의 `data\smart_wms_wcs.db`<br>(`dotnet run`이면 `src/SmartWmsWcs.Presentation/bin/Debug/net10.0-windows/data`) | 프로그램을 끄고 `data` 폴더 삭제 |

## 빌드와 테스트

각각 저장소 루트에서 시작합니다.

```powershell
# AsrsDemo: 테스트는 3분 남짓 걸립니다
cd claude_code/opus56
dotnet build AsrsDemo.sln
dotnet test --solution AsrsDemo.sln
```

```powershell
# SmartWmsWcs
cd gemini/helium/SmartWmsWcs
dotnet build SmartWmsWcs.sln
```

SmartWmsWcs를 빌드하면 `SQLitePCLRaw.lib.e_sqlite3` 2.1.11의 알려진 취약점 경고(NU1903)가 나옵니다. 빌드는 됩니다.

## 폴더 구성

```
├─ claude_code/
│  ├─ 1.아이디어.md       최초 요구사항
│  ├─ 2.프롬프팅.md       구현에 사용한 상세 프롬프트
│  ├─ README.md           AsrsDemo 상세 문서
│  └─ opus56/             AsrsDemo 솔루션 (src, tests)
└─ gemini/
   ├─ 1.아이디어.md       최초 요구사항
   ├─ 2.프롬프팅.md       구현에 사용한 상세 프롬프트
   └─ helium/SmartWmsWcs/ SmartWmsWcs 솔루션 (src)
```

## 제외 범위

두 프로그램 모두 실제 PLC 통신, 로그인과 권한, 여러 사용자의 동시 접속, ERP 연동을 지원하지 않습니다.
