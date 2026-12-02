
using UnityEngine;
using GameAI.AI;

namespace GameAI.Race
{
    [DefaultExecutionOrder(200)]
    [DisallowMultipleComponent]
    public sealed class RubberBandController : MonoBehaviour
    {
        [Header("References")]

        [SerializeField]
        private RaceGapCalculator gapCalculator;

        [SerializeField]
        private WaypointFollower aiFollower;

        [Header("Rubber Band Settings")]

        [SerializeField, Min(0.1f)]
        private float targetGapSeconds = 0.5f;

        [SerializeField, Min(0.001f)]
        private float correctionGain = 0.30f;

        [SerializeField, Range(0f, 0.5f)]
        private float maxSpeedReduction = 0.20f;

        [SerializeField, Range(0f, 0.5f)]
        private float maxSpeedBoost = 0.25f;

        [SerializeField, Min(0.01f)]
        private float multiplierChangeRate = 0.55f;

        [Header("Low Speed Fallback")]

        [SerializeField, Min(0.1f)]
        private float fallbackDistanceThreshold = 8f;

        [SerializeField, Range(0f, 0.5f)]
        private float stoppedPlayerSpeedReduction = 0.25f;

        [Header("Debug")]

        [SerializeField]
        private bool logController = true;

        [SerializeField, Min(0.1f)]
        private float debugLogInterval = 1f;

        private float currentMultiplier = 1f;
        private float nextDebugLogTime;

        private float lastTargetMultiplier = 1f;

        public float CurrentMultiplier => currentMultiplier;

        private void Awake()
        {
            if (gapCalculator == null)
            {
                Debug.LogError(
                    "RubberBandController: RaceGapCalculator is missing.",
                    this
                );

                enabled = false;
                return;
            }

            if (aiFollower == null)
            {
                Debug.LogError(
                    "RubberBandController: WaypointFollower is missing.",
                    this
                );

                enabled = false;
                return;
            }

            Debug.Log(
                "RubberBandController initialized.",
                this
            );
        }

        private void LateUpdate()
        {
            if (gapCalculator == null || aiFollower == null)
                return;

            // По умолчанию сохраняем обычную скорость
            float targetMultiplier = 1f;

            // Используем временной разрыв, если он достоверен
            if (gapCalculator.HasValidTimeGap)
            {
                float timeGap = gapCalculator.SignedTimeGapSeconds;

                // Бот слишком далеко впереди
                // Снижаем его целевую скорость
                if (timeGap > targetGapSeconds)
                {
                    float excessGap = timeGap - targetGapSeconds;

                    float reduction = Mathf.Min(maxSpeedReduction, excessGap * correctionGain);

                    targetMultiplier = 1f - reduction;
                }

                // Бот слишком сильно отстаёт
                // Увеличиваем его целевую скорость
                else if (timeGap < -targetGapSeconds)
                {
                    float excessGap = Mathf.Abs(timeGap) - targetGapSeconds;

                    float boost = Mathf.Min(maxSpeedBoost, excessGap * correctionGain);

                    targetMultiplier = 1f + boost;
                }
            }
            else
            {
                // Если временной разрыв рассчитать нельзя,
                // используем разницу дистанции

                float distanceGap = gapCalculator.DistanceGapMeters;

                // Если бот далеко впереди,
                // а отстающая машина практически стоит,
                // дополнительно ограничиваем скорость бота
                if (distanceGap > fallbackDistanceThreshold)
                {
                    targetMultiplier = 1f - stoppedPlayerSpeedReduction;
                }
            }

            // Плавно изменяем скорость,
            // чтобы не допускать резких скачков
            currentMultiplier = Mathf.MoveTowards(currentMultiplier, targetMultiplier, multiplierChangeRate * Time.deltaTime
            );

            lastTargetMultiplier = targetMultiplier;

            // Передаём результат системе управления ботом
            aiFollower.SetRubberBandSpeedMultiplier(currentMultiplier);

            LogController();
        }

        /// <summary>
        /// Выводит информацию о работе Rubber Banding
        /// </summary>
        private void LogController()
        {
            if (!logController)
                return;

            if (Time.time < nextDebugLogTime)
                return;

            nextDebugLogTime = Time.time + debugLogInterval;

            Debug.Log(
                $"RUBBER BAND | " +
                $"Time gap: " +
                $"{gapCalculator.SignedTimeGapSeconds:+0.00;-0.00;0.00} s | " +
                $"Target multiplier: {lastTargetMultiplier:F2} | " +
                $"Current multiplier: {currentMultiplier:F2}",
                this
            );
        }

        private void OnDisable()
        {
            // При отключении контроллера
            // возвращаем обычную целевую скорость
            if (aiFollower != null)
            {
                aiFollower.SetRubberBandSpeedMultiplier(1f);
            }

            currentMultiplier = 1f;
        }
    }
}
