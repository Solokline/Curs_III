
using UnityEngine;
using GameAI.Track;
using GameAI.Vehicles;

namespace GameAI.AI
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(VehicleController))]
    public sealed class WaypointFollower : MonoBehaviour
    {
        private bool recoveryFailedForCurrentObstacle;

        [Header("References")]

        [SerializeField]
        private WaypointCircuit circuit;

        [SerializeField]
        private VehicleController vehicle;

        [Header("Pure Pursuit Settings")]

        [SerializeField, Min(0.5f)]
        private float lookAheadDistance = 5.5f;

        [SerializeField, Min(0.1f)]
        private float wheelBase = 2.5f;

        [SerializeField, Range(5f, 60f)]
        private float maxSteeringAngle = 35f;

        [Header("Speed Control")]

        [SerializeField, Min(1f)]
        private float cruiseSpeed = 14f;

        [SerializeField, Min(1f)]
        private float cornerSpeed = 9f;

        [SerializeField, Min(0.1f)]
        private float speedResponseRange = 4f;

        [SerializeField, Range(0f, 1f)]
        private float testThrottle = 0.75f;

        [Header("Obstacle Detection")]

        [SerializeField]
        private LayerMask obstacleMask = ~0;

        [SerializeField, Min(0.1f)]
        private float sensorRadius = 0.25f;

        [SerializeField, Min(0.1f)]
        private float sensorHeight = 0.25f;

        [SerializeField, Min(0f)]
        private float sensorForwardOffset = 2.4f;

        [SerializeField, Min(0.1f)]
        private float sensorSideOffset = 0.7f;

        [SerializeField, Min(0.1f)]
        private float minSensorDistance = 2.5f;

        [SerializeField, Min(0.1f)]
        private float maxSensorDistance = 4.5f;

        [SerializeField, Min(0f)]
        private float sensorSpeedFactor = 0.12f;

        [Header("Recovery")]

        [SerializeField]
        private bool enableReverseRecovery = true;

        [SerializeField, Min(0.1f)]
        private float stuckSpeedThreshold = 0.35f;

        [SerializeField, Min(0.1f)]
        private float stuckTime = 1.5f;

        [SerializeField, Min(0.1f)]
        private float reverseDuration = 1.8f;

        [SerializeField, Range(0f, 1f)]
        private float recoveryBrake = 0.65f;

        [SerializeField, Min(0.1f)]
        private float minimumReverseDistance = 1.5f;

        [SerializeField, Min(0f)]
        private float recoveryCooldown = 2.5f;

        [Header("Debug")]

        [SerializeField]
        private bool showGizmos = true;

        private Vector3 currentTarget;
        private bool hasTarget;

        private float blockedTimer;
        private float recoveryTimer;
        private float recoveryCooldownTimer;

        private Vector3 recoveryStartPosition;
        private Vector3 recoveryStartForward;

        private bool isRecovering;

        // Множитель скорости, задаваемый системой Rubber Banding
        private float rubberBandSpeedMultiplier = 1f;

        /// <summary>
        /// Текущий множитель скорости бота
        /// </summary>
        public float CurrentRubberBandSpeedMultiplier => rubberBandSpeedMultiplier;

        /// <summary>
        /// Устанавливает внешний множитель скорости
        /// </summary>
        public void SetRubberBandSpeedMultiplier(float multiplier)
        {
            rubberBandSpeedMultiplier = Mathf.Clamp(multiplier,0.75f,1.25f);
        }

        private void Awake()
        {
            if (vehicle == null)
                vehicle = GetComponent<VehicleController>();

            if (circuit == null)
            {
                Debug.LogError(
                    "WaypointFollower: WaypointCircuit is missing.",
                    this
                );

                enabled = false;
                return;
            }

            if (vehicle == null)
            {
                Debug.LogError(
                    "WaypointFollower: VehicleController is missing.",
                    this
                );

                enabled = false;
                return;
            }

            if (circuit.WaypointCount < 2)
            {
                Debug.LogError(
                    "WaypointFollower: Not enough waypoints.",
                    this
                );

                enabled = false;
            }
        }

        private void Update()
        {
            // Обновление времени ожидания между попытками восстановления
            if (recoveryCooldownTimer > 0f)
            {
                recoveryCooldownTimer = Mathf.Max(0f,recoveryCooldownTimer - Time.deltaTime);
            }

            // Если выполняется восстановление,
            // обычная навигация временно отключается
            if (isRecovering)
            {
                UpdateRecovery();
                return;
            }

            // Получение целевой точки маршрута.
            if (!TryGetLookAheadPoint(transform.position,lookAheadDistance,out currentTarget))
            {
                vehicle.SetInput(0f, 0f, 1f, false);
                hasTarget = false;
                return;
            }

            hasTarget = true;

            // Перевод целевой точки в локальные координаты автомобиля
            Vector3 localTarget = transform.InverseTransformPoint(currentTarget);

            float distanceSquared = localTarget.sqrMagnitude;

            if (distanceSquared < 0.01f)
            {
                vehicle.SetInput(0f, 0f, 0f, false);
                return;
            }

            // Pure Pursuit: расчёт кривизны траектории
            float curvature = 2f * localTarget.x / distanceSquared;

            // Расчёт требуемого угла поворота
            float steeringAngle = Mathf.Atan(wheelBase * curvature) * Mathf.Rad2Deg;

            float steering = Mathf.Clamp(steeringAngle / maxSteeringAngle, -1f, 1f);

            // Проверка препятствий
            if (TryDetectObstacle(out bool playerAhead))
            {
                // Перед другой машиной прекращаем разгон
                vehicle.SetInput(steering,0f,1f,false);

                // Если впереди игрок, ждём освобождения дороги
                if (playerAhead)
                {
                    blockedTimer = 0f;
                    return;
                }

                // Не повторяем неудачную попытку восстановления,
                // пока препятствие не исчезнет
                if (recoveryFailedForCurrentObstacle)
                {
                    blockedTimer = 0f;
                    return;
                }

                // Таймер работает только при фактической остановке
                if (vehicle.SpeedMps < stuckSpeedThreshold)
                {
                    blockedTimer += Time.deltaTime;
                }
                else
                {
                    blockedTimer = 0f;
                }

                // Запускаем восстановление после остановки.
                if (enableReverseRecovery && recoveryCooldownTimer <= 0f && blockedTimer >= stuckTime)
                {
                    StartRecovery();
                }

                return;
            }

            // Препятствий нет — сбрасываем таймер и флаг восстановления
            blockedTimer = 0f;
            recoveryFailedForCurrentObstacle = false;
            // Препятствий нет — сбрасываем таймер
            blockedTimer = 0f;

            // Определение интенсивности поворота
            float turnAmount = Mathf.InverseLerp(0.15f, 0.75f, Mathf.Abs(steering));

            float baseDesiredSpeed = Mathf.Lerp(cruiseSpeed,cornerSpeed,turnAmount);

            float desiredSpeed = baseDesiredSpeed * rubberBandSpeedMultiplier;

            float currentSpeed = Mathf.Max(0f, vehicle.ForwardSpeedMps);

            float speedError = desiredSpeed - currentSpeed;

            // Расчёт управляющего воздействия газа
            float throttle = Mathf.Clamp01(speedError / speedResponseRange) * testThrottle;

            // Расчёт управляющего воздействия тормоза
            float brake = speedError < -0.25f ? Mathf.Clamp01(-speedError / speedResponseRange) : 0f;

            // Обычное движение
            // Задний ход разрешается только в режиме Recovery
            vehicle.SetInput(steering,throttle,brake,false);
        }

        /// <summary>
        /// Проверяет препятствия тремя передними датчиками
        /// Возвращает true, если обнаружено препятствие
        /// Отдельно определяет наличие игрока
        /// </summary>
        private bool TryDetectObstacle(out bool playerAhead)
        {
            playerAhead = false;

            Vector3 origin = transform.position + Vector3.up * sensorHeight + transform.forward * sensorForwardOffset;

            float distance = Mathf.Clamp(minSensorDistance + vehicle.SpeedMps * sensorSpeedFactor, minSensorDistance, maxSensorDistance);

            Vector3 side = transform.right * sensorSideOffset;

            bool obstacleDetected = false;
            bool playerDetected = false;

            // Левый датчик
            if (ProbeObstacle(origin - side,distance, out bool leftPlayer))
            {
                obstacleDetected = true;
                playerDetected |= leftPlayer;
            }

            // Центральный датчик
            if (ProbeObstacle(origin, distance, out bool centerPlayer))
            {
                obstacleDetected = true;
                playerDetected |= centerPlayer;
            }

            // Правый датчик
            if (ProbeObstacle(origin + side, distance, out bool rightPlayer))
            {
                obstacleDetected = true;
                playerDetected |= rightPlayer;
            }

            playerAhead = playerDetected;

            return obstacleDetected;
        }

        /// <summary>
        /// Проверяет пространство вокруг начала датчика
        /// и вдоль направления его движения
        /// </summary>
        /// 
        private bool ProbeObstacle(Vector3 origin,float distance,out bool isPlayer)
        {
            isPlayer = false;

            // Проверяем объекты непосредственно перед датчиком
            Collider[] overlaps = Physics.OverlapSphere(origin,sensorRadius,obstacleMask,QueryTriggerInteraction.Ignore);

            bool vehicleDetected = false;

            foreach (Collider collider in overlaps)
            {
                if (!IsVehicleObstacle(collider))
                    continue;

                vehicleDetected = true;
                isPlayer |= IsPlayerCollider(collider);
            }

            if (vehicleDetected)
                return true;

            // Проверяем пространство впереди автомобиля
            if (Physics.SphereCast(origin,sensorRadius,transform.forward,out RaycastHit hit,distance,obstacleMask,QueryTriggerInteraction.Ignore))
            {
                if (IsVehicleObstacle(hit.collider))
                {
                    isPlayer |= IsPlayerCollider(hit.collider);
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Проверяет, принадлежит ли Collider самому боту
        /// </summary>
        private bool IsOwnCollider(Collider collider)
        {
            Transform hitTransform = collider.transform;

            return hitTransform == transform ||
                   hitTransform.IsChildOf(transform);
        }

        /// <summary>
        /// Проверяет, является ли обнаруженный объект другой машиной.
        /// Статические объекты трассы игнорируются
        /// </summary>
        private bool IsVehicleObstacle(Collider collider)
        {
            if (collider == null || IsOwnCollider(collider))
                return false;

            VehicleController otherVehicle = collider.GetComponentInParent<VehicleController>();

            return otherVehicle != null && otherVehicle != vehicle;
        }

        /// <summary>
        /// Определяет игрока по компоненту PlayerController
        /// или по тегу Player на одном из родителей
        /// </summary>
        private bool IsPlayerCollider(Collider collider)
        {
            if (collider.GetComponentInParent<PlayerController>() != null)
                return true;

            Transform current = collider.transform;

            while (current != null)
            {
                if (current.CompareTag("Player"))
                    return true;

                current = current.parent;
            }

            return false;
        }

        /// <summary>
        /// Начинает процедуру восстановления автомобиля
        /// </summary>
        private void StartRecovery()
        {
            isRecovering = true;

            recoveryTimer = reverseDuration;

            recoveryStartPosition = transform.position;
            recoveryStartForward = transform.forward;

            blockedTimer = 0f;

            // Используем специальную команду заднего хода
            vehicle.SetRecoveryInput(0f,recoveryBrake);

            Debug.Log(
                "AI: Obstacle recovery started.",
                this
            );
        }

        /// <summary>
        /// Управляет движением назад при восстановлении
        /// </summary>

        private void UpdateRecovery()
        {
            recoveryTimer -= Time.deltaTime;

            Vector3 displacement = recoveryStartPosition - transform.position;

            displacement = Vector3.ProjectOnPlane(displacement,Vector3.up);

            Vector3 forward = Vector3.ProjectOnPlane(recoveryStartForward, Vector3.up).normalized;

            float reverseDistance = Vector3.Dot(displacement, forward);

            bool movedEnough = reverseDistance >= minimumReverseDistance;

            if (movedEnough || recoveryTimer <= 0f)
            {
                isRecovering = false;

                blockedTimer = 0f;
                recoveryCooldownTimer = recoveryCooldown;

                // Тормозим автомобиль после восстановления
                vehicle.SetInput(0f,0f,1f,false);

                if (movedEnough)
                {
                    Debug.Log(
                        $"AI: Recovery completed. Reversed {reverseDistance:F2} units.",
                        this
                    );
                }
                else
                {
                    recoveryFailedForCurrentObstacle = true;

                    Debug.LogWarning(
                        $"AI: Recovery failed. Only moved {reverseDistance:F2} units.",
                        this
                    );
                }

                return;
            }

            // Продолжаем задний ход
            vehicle.SetRecoveryInput(0f,recoveryBrake);
        }

        /// <summary>
        /// Находит ближайший сегмент маршрута
        /// и определяет целевую точку впереди автомобиля
        /// </summary>
        private bool TryGetLookAheadPoint(Vector3 position,float lookAhead,out Vector3 target)
        {
            target = Vector3.zero;

            if (circuit == null || circuit.WaypointCount < 2)
                return false;

            int pointCount = circuit.WaypointCount;

            int segmentCount = circuit.IsClosedLoop ? pointCount : pointCount - 1;

            Vector3 planarPosition = new Vector3(position.x, 0f, position.z);

            float minDistanceSquared = float.PositiveInfinity;

            int nearestSegment = -1;
            float nearestT = 0f;

            // Поиск ближайшего сегмента маршрута
            for (int i = 0; i < segmentCount; i++)
            {
                Transform startWaypoint = circuit.GetWaypoint(i);

                Transform endWaypoint = circuit.GetWaypoint(i + 1);

                if (startWaypoint == null || endWaypoint == null)
                    continue;

                Vector3 start = Flatten(startWaypoint.position);

                Vector3 end = Flatten(endWaypoint.position);

                Vector3 segment = end - start;

                float segmentLengthSquared = segment.sqrMagnitude;

                if (segmentLengthSquared < 0.0001f)
                    continue;

                float t = Mathf.Clamp01(Vector3.Dot(planarPosition - start, segment) / segmentLengthSquared);

                Vector3 projection = start + segment * t;

                float distanceSquared = (planarPosition - projection).sqrMagnitude;

                if (distanceSquared < minDistanceSquared)
                {
                    minDistanceSquared = distanceSquared;
                    nearestSegment = i;
                    nearestT = t;
                }
            }

            if (nearestSegment < 0)
                return false;

            // Находим проекцию автомобиля на ближайший сегмент
            Vector3 segmentStart = Vector3.Lerp(Flatten(circuit.GetWaypoint(nearestSegment).position),Flatten(circuit.GetWaypoint(nearestSegment + 1).position),nearestT);

            float remainingDistance = lookAhead;

            int currentSegment = nearestSegment;

            // Продвигаемся вперёд по маршруту
            // на заданное расстояние Look Ahead
            for (int step = 0; step < segmentCount; step++)
            {
                Transform nextWaypoint = circuit.GetWaypoint(currentSegment + 1);

                if (nextWaypoint == null)
                    return false;

                Vector3 segmentEnd = Flatten(nextWaypoint.position);

                float segmentLength = Vector3.Distance(segmentStart, segmentEnd);

                if (segmentLength > 0.0001f)
                {
                    if (remainingDistance <= segmentLength)
                    {
                        float t = remainingDistance / segmentLength;

                        target = Vector3.Lerp(segmentStart,segmentEnd, t);

                        target.y = position.y;

                        return true;
                    }

                    remainingDistance -= segmentLength;
                }

                // Для незамкнутой трассы не выходим
                // за последнюю контрольную точку.
                if (!circuit.IsClosedLoop && currentSegment == segmentCount - 1)
                {
                    target = segmentEnd;
                    target.y = position.y;

                    return true;
                }

                currentSegment = (currentSegment + 1) % segmentCount;

                segmentStart = segmentEnd;
            }

            return false;
        }

        private static Vector3 Flatten(Vector3 position)
        {
            return new Vector3(position.x,0f,position.z);
        }

        private void OnDisable()
        {
            if (vehicle != null)
                vehicle.SetInput(0f, 0f, 0f, false);
        }

        /// <summary>
        /// Отображение целевой точки и датчиков в Scene
        /// </summary>
        private void OnDrawGizmos()
        {
            if (!showGizmos)
                return;

            if (hasTarget)
            {
                Gizmos.color = Color.yellow;

                Gizmos.DrawSphere(currentTarget,0.4f);

                Gizmos.DrawLine(transform.position,currentTarget);
            }

            Vector3 origin = transform.position + Vector3.up * sensorHeight + transform.forward * sensorForwardOffset;

            Vector3 side = transform.right * sensorSideOffset;

            float distance = maxSensorDistance;

            Gizmos.color = Color.red;

            // Левый датчик
            Gizmos.DrawLine(origin - side, origin - side + transform.forward * distance);

            Gizmos.DrawWireSphere(origin - side + transform.forward * distance,sensorRadius);

            // Центральный датчик
            Gizmos.DrawLine(
                origin,
                origin + transform.forward * distance
            );

            Gizmos.DrawWireSphere(
                origin + transform.forward * distance,
                sensorRadius
            );

            // Правый датчик
            Gizmos.DrawLine(
                origin + side,
                origin + side + transform.forward * distance
            );

            Gizmos.DrawWireSphere(
                origin + side + transform.forward * distance,
                sensorRadius
            );
        }
    }
}
