# Unity Combat System

Unity 6 기반의 3인칭 액션 게임에서 직접 구현한 플레이어 전투 및 특수 스킬 시스템입니다.

## 주요 기능

- 3단계 연속 공격 및 콤보 입력 버퍼링
- 공격별 애니메이션 속도 제어
- 공격 중 이동 제한 및 전진 이동 처리
- 범위 기반 공격 판정
- 동일 공격의 중복 데미지 방지
- SP 소모 및 특수 스킬 발동
- 기본 공격 강화 및 독립적인 특수 공격
- 특수 스킬 이펙트 및 전투 효과음 연동

## 개발 환경

- Unity 6
- C#
- Unity Input System
- Animator
- Rigidbody

## 의존성 및 참고사항

본 저장소는 기존 게임 프로젝트에서 직접 구현한 전투 시스템의 소스코드를 추출하여 정리한 것입니다.

다음과 같은 기존 프로젝트의 클래스 및 데이터 타입에 의존합니다.

- PlayerMove
- PlayerStatus
- SwordEquipController
- SpecialSkillData
- SpecialSkillActivationType
- OneShotDamageType
- GameAudioManager
- PillarBoss
- ChancellorBoss

전체 실행 가능한 게임 프로젝트가 아닌 전투 시스템의 핵심 로직을 공유하기 위한 저장소입니다.
