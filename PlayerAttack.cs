using UnityEngine;
using UnityEngine.InputSystem;
using System.Collections;
using System.Collections.Generic;

public class PlayerAttack : MonoBehaviour
{
    public Animator animator;

    [Header("Sword")]
    public SwordEquipController swordEquipController;

    [Header("Status")]
    public PlayerStatus playerStatus;
    public float specialSpCost = 30f;

    [Header("Movement During Attack")]
    public PlayerMove playerMove;
    public Rigidbody rb;
    public bool lockMovementDuringAttack = true;
    public float attack1ForwardStepSpeed = 2.4f;
    public float attack2ForwardStepSpeed = 3.0f;
    public float attack3ForwardStepSpeed = 3.4f;
    public float oneShotSpecialForwardStepSpeed = 3.2f;
    public float attackForwardStepDuration = 0.18f;

    [Header("Attack Speed")]
    public float attack1Speed = 1.25f;
    public float attack2Speed = 1.4f;
    public float attack3Speed = 1.35f;
    public float oneShotSpecialSpeed = 1.15f;

    [Header("Combo Input Window")]
    [Range(0f, 1f)] public float comboInputWindowStart = 0.15f;
    [Range(0f, 1f)] public float comboInputWindowEnd = 0.82f;

    [Header("Damage")]
    public float attack1Damage = 50f;
    public float attack2Damage = 50f;
    public float attack3Damage = 70f;
    public float oneShotSpecialBaseDamage = 80f;

    [Header("Hit Check")]
    public Transform attackPoint;
    public float attackRadius = 1.2f;
    public LayerMask enemyLayer;

    [Header("Special Skill VFX")]
    public Transform specialEffectSpawnPoint;
    public GameObject specialEffectPrefab;
    public float specialEffectLifeTime = 1.0f;
    public bool specialModeOn = false;

    [Header("Equipped Special Skill")]
    public SpecialSkillData equippedSpecialSkill;

    private readonly HashSet<Transform> hitRoots = new HashSet<Transform>();
    private readonly HashSet<int> processedAttackIndices = new HashSet<int>();

    private int lastAttackIndex = 0;
    private int lastMovementAttackIndex = 0;
    private int currentSpecialEffectAttackIndex = 0;
    private int bufferedFromAttackIndex = 0;
    private int ignoredRepeatedAttackIndex = 0;

    private bool waitingForAttackState;
    private bool specialPaidForCurrentAttack;
    private bool specialAvailableForCurrentAttack;
    private bool movementLockedByAttack;
    private bool specialEffectSpawnedForCurrentAttack;
    private int lastSwingSfxAttackIndex = 0;

    private Coroutine attackForwardStepRoutine;
    private SpecialSkillData activeOneShotSpecialSkill;

    [Header("Audio")]
    public AudioClip swordSwingSfx;
    public AudioClip attack1SwingSfx;
    public AudioClip attack2SwingSfx;
    public AudioClip attack3SwingSfx;
    public AudioClip swordHitSfx;

    void Awake()
    {
        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        if (swordEquipController == null)
            swordEquipController = GetComponent<SwordEquipController>();

        if (playerStatus == null)
            playerStatus = GetComponent<PlayerStatus>();

        if (playerMove == null)
            playerMove = GetComponent<PlayerMove>();

        if (rb == null)
            rb = GetComponent<Rigidbody>();
    }

    public void EquipSpecialSkill(SpecialSkillData skill)
    {
        equippedSpecialSkill = skill;
        activeOneShotSpecialSkill = null;
        specialModeOn = false;

        if (skill == null)
        {
            specialSpCost = 0f;
            specialEffectPrefab = null;
            specialEffectLifeTime = 0f;
            Debug.Log("Special skill unequipped");
            return;
        }

        specialSpCost = skill.spCost;
        specialEffectPrefab = skill.effectPrefab;
        specialEffectLifeTime = skill.effectLifeTime;

        Debug.Log($"Special skill equipped: {skill.displayName}");
    }

    void Update()
    {
        if (animator == null) return;

        HandleSpecialToggleInput();
        HandleAttackInput();
        AdjustAttackSpeed();
        UpdateAttackMovementLock();
        CheckHit();
        ResetAttackRuntimeStateWhenIdle();
    }

    void HandleSpecialToggleInput()
    {
        if (Keyboard.current == null || !Keyboard.current.digit2Key.wasPressedThisFrame)
            return;

        if (equippedSpecialSkill == null)
        {
            specialModeOn = false;
            Debug.Log("Special mode unavailable: no special skill equipped");
            return;
        }

        specialModeOn = !specialModeOn;
        Debug.Log("Special mode: " + (specialModeOn ? "ON" : "OFF"));
    }

    void HandleAttackInput()
    {
        if (Mouse.current == null || !Mouse.current.leftButton.wasPressedThisFrame)
            return;

        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
        bool isAttacking = animator.GetBool("IsAttacking") || IsAnyAttackState(state) || waitingForAttackState;

        if (!isAttacking)
        {
            if (!CanStartAttack())
                return;

            StartAttack();
            return;
        }

        BufferNextAttack(state);
    }

    bool CanStartAttack()
    {
        if (swordEquipController != null && (!swordEquipController.IsDrawn || swordEquipController.IsBusy))
            return false;

        if (playerMove != null && playerMove.movementLocked)
            return false;

        return true;
    }

    void StartAttack()
    {
        if (TryStartOneShotSpecialAttack())
            return;

        StartNormalAttack();
    }

    bool TryStartOneShotSpecialAttack()
    {
        if (!specialModeOn)
            return false;

        if (equippedSpecialSkill == null)
            return false;

        if (equippedSpecialSkill.activationType != SpecialSkillActivationType.OneShotAnimation)
            return false;

        if (string.IsNullOrEmpty(equippedSpecialSkill.animatorTriggerName))
        {
            Debug.LogWarning($"One-shot special has no animator trigger: {equippedSpecialSkill.displayName}");
            return false;
        }

        if (playerStatus != null && !playerStatus.TryUseSp(equippedSpecialSkill.spCost))
        {
            specialModeOn = false;
            Debug.Log("Special mode OFF: not enough SP");
            return false;
        }

        ResetComboAnimatorBools();
        animator.ResetTrigger(equippedSpecialSkill.animatorTriggerName);
        animator.SetTrigger(equippedSpecialSkill.animatorTriggerName);

        ResetAttackRuntimeValues();

        activeOneShotSpecialSkill = equippedSpecialSkill;
        specialPaidForCurrentAttack = true;
        specialAvailableForCurrentAttack = true;
        waitingForAttackState = true;

        specialModeOn = false;
        return true;
    }

    void StartNormalAttack()
    {
        PlaySwordSwingSfxEarly(1);

        ResetComboAnimatorBools();
        animator.ResetTrigger("Attack");
        animator.SetTrigger("Attack");

        ResetAttackRuntimeValues();

        lastSwingSfxAttackIndex = 1;
        activeOneShotSpecialSkill = null;
        waitingForAttackState = true;
    }

    void BufferNextAttack(AnimatorStateInfo state)
    {
        int attackIndex = GetBasicAttackIndex(state);

        if (attackIndex <= 0)
            return;

        if (attackIndex >= 3)
        {
            ResetComboAnimatorBools();
            return;
        }

        if (!IsInComboInputWindow(state))
            return;

        if (bufferedFromAttackIndex == attackIndex)
            return;

        bufferedFromAttackIndex = attackIndex;

        if (attackIndex == 1)
        {
            PlaySwordSwingSfxEarly(2);

            animator.SetBool("Attack2Ready", true);
            animator.SetBool("Attack3Ready", false);
        }
        else if (attackIndex == 2)
        {
            PlaySwordSwingSfxEarly(3);

            animator.SetBool("Attack2Ready", false);
            animator.SetBool("Attack3Ready", true);
        }
    }

    bool IsInComboInputWindow(AnimatorStateInfo state)
    {
        float normalizedTime = state.normalizedTime % 1f;
        return normalizedTime >= comboInputWindowStart && normalizedTime <= comboInputWindowEnd;
    }

    void AdjustAttackSpeed()
    {
        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);

        if (state.IsName("Attack1"))
            animator.speed = attack1Speed;
        else if (state.IsName("Attack2"))
            animator.speed = attack2Speed;
        else if (state.IsName("Attack3"))
            animator.speed = attack3Speed;
        else if (IsCurrentOneShotSpecialState(state))
            animator.speed = oneShotSpecialSpeed;
        else
            animator.speed = 1.0f;
    }

    void UpdateAttackMovementLock()
    {
        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);

        int currentAttackIndex = GetCurrentAttackIndex(state);

        if (currentAttackIndex == lastMovementAttackIndex)
            return;

        lastMovementAttackIndex = currentAttackIndex;

        if (currentAttackIndex == 0)
        {
            EndAttackMovementLock();
            return;
        }

        BeginAttackMovementLock(currentAttackIndex);
    }

    void BeginAttackMovementLock(int attackIndex)
    {
        if (lockMovementDuringAttack && playerMove != null && !movementLockedByAttack)
        {
            playerMove.movementLocked = true;
            movementLockedByAttack = true;
        }

        if (attackForwardStepRoutine != null)
            StopCoroutine(attackForwardStepRoutine);

        float stepSpeed = attack1ForwardStepSpeed;

        if (attackIndex == 2)
            stepSpeed = attack2ForwardStepSpeed;
        else if (attackIndex == 3)
            stepSpeed = attack3ForwardStepSpeed;
        else if (attackIndex >= 100)
            stepSpeed = oneShotSpecialForwardStepSpeed;

        attackForwardStepRoutine = StartCoroutine(AttackForwardStepRoutine(stepSpeed));
    }

    void EndAttackMovementLock()
    {
        if (attackForwardStepRoutine != null)
        {
            StopCoroutine(attackForwardStepRoutine);
            attackForwardStepRoutine = null;
        }

        if (movementLockedByAttack && playerMove != null)
        {
            playerMove.movementLocked = false;
            movementLockedByAttack = false;
        }
    }

    IEnumerator AttackForwardStepRoutine(float stepSpeed)
    {
        float elapsed = 0f;

        while (elapsed < attackForwardStepDuration)
        {
            if (rb != null)
            {
                Vector3 forward = transform.forward;
                forward.y = 0f;
                forward.Normalize();

                Vector3 velocity = rb.linearVelocity;
                velocity.x = forward.x * stepSpeed;
                velocity.z = forward.z * stepSpeed;
                rb.linearVelocity = velocity;
            }

            elapsed += Time.deltaTime;
            yield return null;
        }

        if (rb != null)
        {
            Vector3 velocity = rb.linearVelocity;
            velocity.x = 0f;
            velocity.z = 0f;
            rb.linearVelocity = velocity;
        }

        attackForwardStepRoutine = null;
    }

    void CheckHit()
    {
        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);

        int currentAttackIndex;
        float currentDamage;
        bool isOneShotSpecial;

        if (!TryGetCurrentAttackInfo(state, out currentAttackIndex, out currentDamage, out isOneShotSpecial))
            return;

        waitingForAttackState = false;

        if (ignoredRepeatedAttackIndex == currentAttackIndex)
            return;

        if (lastAttackIndex != currentAttackIndex)
        {
            if (processedAttackIndices.Contains(currentAttackIndex))
            {
                ignoredRepeatedAttackIndex = currentAttackIndex;
                ResetComboAnimatorBools();
                return;
            }

            processedAttackIndices.Add(currentAttackIndex);

            if (lastSwingSfxAttackIndex != currentAttackIndex)
                PlaySwordSwingSfxEarly(currentAttackIndex);

            hitRoots.Clear();
            lastAttackIndex = currentAttackIndex;
            currentSpecialEffectAttackIndex = currentAttackIndex;
            ignoredRepeatedAttackIndex = 0;

            specialEffectSpawnedForCurrentAttack = false;

            if (currentAttackIndex == 3)
                ResetComboAnimatorBools();

            if (isOneShotSpecial)
            {
                specialPaidForCurrentAttack = true;
                specialAvailableForCurrentAttack = true;
                SpawnSpecialEffectOnce();
            }
            else
            {
                specialPaidForCurrentAttack = false;
                specialAvailableForCurrentAttack = false;
                TryActivateSpecialForCurrentAttack();
            }
        }

        if (isOneShotSpecial)
        {
            CheckOneShotSpecialHit(currentAttackIndex, currentDamage);
            return;
        }

        CheckBasicAttackHit(currentAttackIndex, currentDamage);
    }

    void CheckBasicAttackHit(int currentAttackIndex, float currentDamage)
    {
        if (attackPoint == null)
            return;

        Collider[] hits = Physics.OverlapSphere(
            attackPoint.position,
            attackRadius,
            enemyLayer
        );

        foreach (Collider hit in hits)
            ApplyDamageToHitCollider(hit, currentAttackIndex, currentDamage);
    }

    void CheckOneShotSpecialHit(int currentAttackIndex, float currentDamage)
    {
        SpecialSkillData skill = activeOneShotSpecialSkill != null
            ? activeOneShotSpecialSkill
            : equippedSpecialSkill;

        if (skill == null)
            return;

        Transform basePoint = GetSpecialEffectSpawnPoint();
        Vector3 origin = basePoint.TransformPoint(skill.oneShotDamageLocalOffset);

        if (skill.oneShotDamageType == OneShotDamageType.ForwardSphereCast)
        {
            Vector3 direction = transform.forward;
            direction.y = 0f;

            if (direction.sqrMagnitude <= 0.001f)
                direction = transform.forward;

            direction.Normalize();

            RaycastHit[] hits = Physics.SphereCastAll(
                origin,
                skill.oneShotRadius,
                direction,
                skill.oneShotRange,
                enemyLayer
            );

            foreach (RaycastHit hit in hits)
                ApplyDamageToHitCollider(hit.collider, currentAttackIndex, currentDamage);

            return;
        }

        if (skill.oneShotDamageType == OneShotDamageType.AroundArea)
        {
            Collider[] hits = Physics.OverlapSphere(
                origin,
                skill.oneShotRadius,
                enemyLayer
            );

            foreach (Collider hit in hits)
                ApplyDamageToHitCollider(hit, currentAttackIndex, currentDamage);

            return;
        }

        Vector3 meleeOrigin = attackPoint != null ? attackPoint.position : origin;
        float meleeRadius = attackPoint != null ? attackRadius : skill.oneShotRadius;

        Collider[] meleeHits = Physics.OverlapSphere(
            meleeOrigin,
            meleeRadius,
            enemyLayer
        );

        foreach (Collider hit in meleeHits)
            ApplyDamageToHitCollider(hit, currentAttackIndex, currentDamage);
    }

    void ApplyDamageToHitCollider(Collider hit, int currentAttackIndex, float currentDamage)
    {
        if (hit == null)
            return;

        Transform root = hit.transform.root;

        if (hitRoots.Contains(root))
            return;

        hitRoots.Add(root);
        if (GameAudioManager.Instance != null)
            GameAudioManager.Instance.PlaySfx(swordHitSfx);

        SpecialSkillData damageSkill = activeOneShotSpecialSkill != null
            ? activeOneShotSpecialSkill
            : equippedSpecialSkill;

        float finalDamage = currentDamage;

        if (specialAvailableForCurrentAttack)
            finalDamage = ApplySpecialSkillDamage(currentDamage, damageSkill);

        Debug.Log($"Attack{currentAttackIndex} hit! Damage: {finalDamage}, Target: {root.name}");

        PillarBoss pillarBoss = hit.GetComponentInParent<PillarBoss>();
        if (pillarBoss != null)
        {
            pillarBoss.TakeDamage(finalDamage);
            Debug.Log($"PillarBoss damage applied: {finalDamage}");
            return;
        }

        ChancellorBoss chancellorBoss = hit.GetComponentInParent<ChancellorBoss>();
        if (chancellorBoss != null)
        {
            chancellorBoss.TakeDamage(finalDamage);
            Debug.Log($"ChancellorBoss damage applied: {finalDamage}");
            return;
        }

        root.SendMessage(
            "TakeDamage",
            finalDamage,
            SendMessageOptions.DontRequireReceiver
        );

        root.SendMessage(
            "OnHit",
            SendMessageOptions.DontRequireReceiver
        );

        Debug.Log($"Damage applied by SendMessage: {finalDamage}");
    }

    bool TryGetCurrentAttackInfo(AnimatorStateInfo state, out int attackIndex, out float damage, out bool isOneShotSpecial)
    {
        isOneShotSpecial = false;

        if (state.IsName("Attack1"))
        {
            attackIndex = 1;
            damage = attack1Damage;
            return true;
        }

        if (state.IsName("Attack2"))
        {
            attackIndex = 2;
            damage = attack2Damage;
            return true;
        }

        if (state.IsName("Attack3"))
        {
            attackIndex = 3;
            damage = attack3Damage;
            return true;
        }

        if (IsCurrentOneShotSpecialState(state))
        {
            attackIndex = 100;
            damage = oneShotSpecialBaseDamage;
            isOneShotSpecial = true;
            return true;
        }

        attackIndex = 0;
        damage = 0f;
        return false;
    }

    int GetBasicAttackIndex(AnimatorStateInfo state)
    {
        if (state.IsName("Attack1"))
            return 1;

        if (state.IsName("Attack2"))
            return 2;

        if (state.IsName("Attack3"))
            return 3;

        return 0;
    }

    int GetCurrentAttackIndex(AnimatorStateInfo state)
    {
        int basicAttackIndex = GetBasicAttackIndex(state);

        if (basicAttackIndex > 0)
            return basicAttackIndex;

        if (IsCurrentOneShotSpecialState(state))
            return 100;

        return 0;
    }

    bool IsAnyAttackState(AnimatorStateInfo state)
    {
        return GetCurrentAttackIndex(state) > 0;
    }

    bool IsCurrentOneShotSpecialState(AnimatorStateInfo state)
    {
        if (activeOneShotSpecialSkill == null)
            return false;

        if (string.IsNullOrEmpty(activeOneShotSpecialSkill.animatorStateName))
            return false;

        return state.IsName(activeOneShotSpecialSkill.animatorStateName);
    }

    void ResetAttackRuntimeStateWhenIdle()
    {
        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);

        if (IsAnyAttackState(state))
            return;

        if (waitingForAttackState)
            return;

        ResetAttackRuntimeValues();
        ResetComboAnimatorBools();

        if (animator.GetBool("IsAttacking"))
            animator.SetBool("IsAttacking", false);
    }

    void ResetAttackRuntimeValues()
    {
        hitRoots.Clear();
        processedAttackIndices.Clear();

        lastAttackIndex = 0;
        lastMovementAttackIndex = 0;
        currentSpecialEffectAttackIndex = 0;
        bufferedFromAttackIndex = 0;
        ignoredRepeatedAttackIndex = 0;
        lastSwingSfxAttackIndex = 0;

        specialPaidForCurrentAttack = false;
        specialAvailableForCurrentAttack = false;
        specialEffectSpawnedForCurrentAttack = false;

        activeOneShotSpecialSkill = null;
    }

    void ResetComboAnimatorBools()
    {
        animator.SetBool("Attack2Ready", false);
        animator.SetBool("Attack3Ready", false);
    }

    float ApplySpecialSkillDamage(float baseDamage, SpecialSkillData skill)
    {
        if (skill == null)
            return baseDamage;

        return baseDamage * skill.damageMultiplier + skill.bonusDamage;
    }

    bool CanUseSpecialForThisAttack()
    {
        if (!specialModeOn)
            return false;

        if (equippedSpecialSkill == null)
        {
            specialModeOn = false;
            return false;
        }

        if (equippedSpecialSkill.activationType == SpecialSkillActivationType.OneShotAnimation)
            return false;

        if (!specialPaidForCurrentAttack)
        {
            specialPaidForCurrentAttack = true;

            if (playerStatus == null)
            {
                specialAvailableForCurrentAttack = true;
            }
            else
            {
                specialAvailableForCurrentAttack = playerStatus.TryUseSp(specialSpCost);
            }

            if (!specialAvailableForCurrentAttack)
            {
                specialModeOn = false;
                Debug.Log("Special mode OFF: not enough SP");
            }
        }

        return specialAvailableForCurrentAttack;
    }

    void TryActivateSpecialForCurrentAttack()
    {
        if (!CanUseSpecialForThisAttack())
            return;

        SpawnSpecialEffectOnce();
    }

    void SpawnSpecialEffectOnce()
    {
        if (specialEffectSpawnedForCurrentAttack)
            return;

        SpawnSpecialEffect();
        specialEffectSpawnedForCurrentAttack = true;
    }

    void SpawnSpecialEffect()
    {
        SpecialSkillData effectSkill = activeOneShotSpecialSkill != null
            ? activeOneShotSpecialSkill
            : equippedSpecialSkill;

        GameObject effectPrefab = GetSpecialEffectPrefab(effectSkill);

        if (effectPrefab == null)
        {
            Debug.LogWarning("Special effect missing: equipped skill has no effect prefab");
            return;
        }

        Transform spawnPoint = GetSpecialEffectSpawnPoint();

        Vector3 localOffset = GetSpecialEffectLocalOffset(effectSkill);
        Vector3 eulerOffset = GetSpecialEffectEulerOffset(effectSkill);

        bool parentToSpawnPoint = effectSkill != null
            && effectSkill.parentEffectToSpawnPoint;

        Vector3 spawnPosition = spawnPoint.TransformPoint(localOffset);
        Quaternion spawnRotation = spawnPoint.rotation * Quaternion.Euler(eulerOffset);

        GameObject effect = Instantiate(
            effectPrefab,
            spawnPosition,
            spawnRotation,
            parentToSpawnPoint ? spawnPoint : null
        );

        ParticleSystem[] particles = effect.GetComponentsInChildren<ParticleSystem>();

        foreach (ParticleSystem particle in particles)
            particle.Play(true);

        if (effectSkill != null && GameAudioManager.Instance != null)
            GameAudioManager.Instance.PlaySfx(effectSkill.castSfx);

        float configuredLifeTime = effectSkill != null
            ? effectSkill.effectLifeTime
            : specialEffectLifeTime;

        float lifeTime = Mathf.Max(
            configuredLifeTime,
            GetParticleEffectLifetime(particles, configuredLifeTime)
        );

        Destroy(effect, Mathf.Max(0.1f, lifeTime + 0.1f));
    }

    GameObject GetSpecialEffectPrefab(SpecialSkillData skill)
    {
        if (skill == null)
            return specialEffectPrefab;

        if (skill.activationType != SpecialSkillActivationType.BasicAttackEnhance)
            return skill.effectPrefab;

        if (currentSpecialEffectAttackIndex == 1 && skill.attack1EffectPrefab != null)
            return skill.attack1EffectPrefab;

        if (currentSpecialEffectAttackIndex == 2 && skill.attack2EffectPrefab != null)
            return skill.attack2EffectPrefab;

        if (currentSpecialEffectAttackIndex == 3 && skill.attack3EffectPrefab != null)
            return skill.attack3EffectPrefab;

        return skill.effectPrefab;
    }

    Vector3 GetSpecialEffectLocalOffset(SpecialSkillData skill)
    {
        if (skill == null)
            return Vector3.zero;

        if (skill.activationType != SpecialSkillActivationType.BasicAttackEnhance)
            return skill.effectLocalOffset;

        if (currentSpecialEffectAttackIndex == 1)
            return skill.attack1EffectLocalOffset;

        if (currentSpecialEffectAttackIndex == 2)
            return skill.attack2EffectLocalOffset;

        if (currentSpecialEffectAttackIndex == 3)
            return skill.attack3EffectLocalOffset;

        return skill.effectLocalOffset;
    }

    Vector3 GetSpecialEffectEulerOffset(SpecialSkillData skill)
    {
        if (skill == null)
            return Vector3.zero;

        if (skill.activationType != SpecialSkillActivationType.BasicAttackEnhance)
            return skill.effectEulerOffset;

        if (currentSpecialEffectAttackIndex == 1)
            return skill.attack1EffectEulerOffset;

        if (currentSpecialEffectAttackIndex == 2)
            return skill.attack2EffectEulerOffset;

        if (currentSpecialEffectAttackIndex == 3)
            return skill.attack3EffectEulerOffset;

        return skill.effectEulerOffset;
    }

    Transform GetSpecialEffectSpawnPoint()
    {
        if (specialEffectSpawnPoint != null)
            return specialEffectSpawnPoint;

        if (attackPoint != null)
            return attackPoint;

        return transform;
    }

    float GetParticleEffectLifetime(ParticleSystem[] particles, float fallbackLifeTime)
    {
        float longestLifeTime = fallbackLifeTime > 0f ? fallbackLifeTime : 1f;

        if (particles == null)
            return longestLifeTime;

        foreach (ParticleSystem particle in particles)
        {
            if (particle == null)
                continue;

            ParticleSystem.MainModule main = particle.main;

            if (main.loop)
                continue;

            float particleLifeTime =
                main.startDelay.constantMax +
                main.duration +
                main.startLifetime.constantMax;

            longestLifeTime = Mathf.Max(longestLifeTime, particleLifeTime);
        }

        return longestLifeTime;
    }

    void OnDrawGizmosSelected()
    {
        if (attackPoint == null) return;

        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(attackPoint.position, attackRadius);
    }
    void PlaySwordSwingSfx(int attackIndex)
    {
        if (GameAudioManager.Instance == null)
            return;

        AudioClip clip = swordSwingSfx;

        if (attackIndex == 1 && attack1SwingSfx != null)
            clip = attack1SwingSfx;
        else if (attackIndex == 2 && attack2SwingSfx != null)
            clip = attack2SwingSfx;
        else if (attackIndex == 3 && attack3SwingSfx != null)
            clip = attack3SwingSfx;

        GameAudioManager.Instance.PlaySfx(clip);
    }

    void PlaySwordSwingSfxEarly(int attackIndex)
    {
        if (GameAudioManager.Instance == null)
            return;

        if (lastSwingSfxAttackIndex == attackIndex)
            return;

        AudioClip clip = swordSwingSfx;

        if (attackIndex == 1 && attack1SwingSfx != null)
            clip = attack1SwingSfx;
        else if (attackIndex == 2 && attack2SwingSfx != null)
            clip = attack2SwingSfx;
        else if (attackIndex == 3 && attack3SwingSfx != null)
            clip = attack3SwingSfx;

        GameAudioManager.Instance.PlaySfx(clip);
        lastSwingSfxAttackIndex = attackIndex;
    }
}