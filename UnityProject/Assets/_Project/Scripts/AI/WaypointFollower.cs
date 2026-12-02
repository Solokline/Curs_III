using UnityEngine;
using GameAI.Track;
using GameAI.Vehicles;

namespace GameAI.AI
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(VehicleController))]
    public sealed class WaypointFollower : MonoBehaviour
    {
        private struct ObstacleInfo
        {
            public bool detected;
            public bool playerAhead;
            public bool leftHit;
            public bool centerHit;
            public bool rightHit;
            public float closestDistance;
            public float obstacleForwardSpeed;
            public Transform obstacleTransform;
        }

        [Header("References")]

        [SerializeField]
        private WaypointCircuit circuit;

        [SerializeField]
        private VehicleController vehicle;

        [Header("Pure Pursuit Settings")]

        [SerializeField, Min(0.5f)]
        private float lookAheadDistance = 7.5f;

        [SerializeField, Min(0f)]
        private float lookAheadSpeedFactor = 0.35f;

        [SerializeField, Min(1f)]
        private float maxLookAheadDistance = 22f;

        [SerializeField, Min(0.1f)]
        private float wheelBase = 2.5f;

        [SerializeField, Range(5f, 60f)]
        private float maxSteeringAngle = 35f;

        [Header("Speed Control")]

        [SerializeField, Min(1f)]
        private float cruiseSpeed = 35.5f;

        [SerializeField, Min(1f)]
        private float cornerSpeed = 33f;

        [SerializeField, Min(0.1f)]
        private float speedResponseRange = 3f;

        [SerializeField, Range(0f, 1f)]
        private float testThrottle = 1f;

        [SerializeField, Range(0.2f, 1f)]
        private float cornerBrakingMargin = 0.75f;

        [SerializeField, Min(0f)]
        private float cornerApexBuffer = 2f;

        [Header("Obstacle Detection")]

        [SerializeField]
        private LayerMask obstacleMask = ~0;

        [SerializeField, Min(0.1f)]
        private float sensorRadius = 0.45f;

        [SerializeField]
        private float sensorHeight = 0f;

        [SerializeField, Min(0f)]
        private float sensorForwardOffset = 2.4f;

        [SerializeField, Min(0.1f)]
        private float sensorSideOffset = 0.55f;

        [SerializeField, Min(0.1f)]
        private float minSensorDistance = 3.5f;

        [SerializeField, Min(0.1f)]
        private float maxSensorDistance = 18f;

        [SerializeField, Min(0f)]
        private float sensorSpeedFactor = 0.4f;

        [SerializeField, Range(0f, 1f)]
        private float avoidanceSteerStrength = 0.45f;

        [SerializeField, Min(0f)]
        private float overtakeLateralOffset = 4.5f;

        [Header("Recovery")]

        [SerializeField]
        private bool enableReverseRecovery = true;

        [SerializeField, Min(0.1f)]
        private float stuckSpeedThreshold = 0.5f;

        [SerializeField, Min(0.1f)]
        private float stuckTime = 1.2f;

        [SerializeField, Min(0.1f)]
        private float reverseDuration = 1.6f;

        [SerializeField, Range(0f, 1f)]
        private float recoveryBrake = 0.75f;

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
        private float recoverySteering;

        private float currentOvertakeOffset;
        private float overtakeHoldTimer;

        private Vector3 recoveryStartPosition;
        private Vector3 recoveryStartForward;

        private bool isRecovering;

        // Множитель скорости, задаваемый системой Rubber Banding
        private float rubberBandSpeedMultiplier = 1f;

        private float desiredSpeedMps;

        /// <summary>
        /// Текущий множитель скорости бота
        /// </summary>
        public float CurrentRubberBandSpeedMultiplier => rubberBandSpeedMultiplier;

        public float DesiredSpeedMps => desiredSpeedMps;

        public bool IsRecovering => isRecovering;

        /// <summary>
        /// Устанавливает внешний множитель скорости
        /// </summary>
        public void SetRubberBandSpeedMultiplier(float multiplier)
        {
            rubberBandSpeedMultiplier = Mathf.Clamp(multiplier, 0.75f, 1.25f);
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

        private void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            desiredSpeedMps = 0f;
            // Обновление времени ожидания между попытками восстановления
            if (recoveryCooldownTimer > 0f)
            {
                recoveryCooldownTimer = Mathf.Max(0f, recoveryCooldownTimer - dt);
            }

            // Если выполняется восстановление, обычная навигация временно отключается
            if (isRecovering)
            {
                UpdateRecovery(dt);
                return;
            }

            float currentSpeed = Mathf.Max(0f, vehicle.ForwardSpeedMps);

            // Поиск ближайшей проекции на маршрут
            if (!TryFindNearestPointOnCircuit(
                transform.position,
                out int nearestSegment,
                out float nearestT,
                out Vector3 nearestRoutePoint,
                out Vector3 nearestRouteRight))
            {
                vehicle.SetInput(0f, 0f, 1f, false);
                hasTarget = false;
                return;
            }

            // Проверка препятствий (других автомобилей) для своевременного перестроения на обгон
            float sensorDistance = GetCurrentSensorDistance();
            ObstacleInfo obstacle = DetectObstacle(sensorDistance);

            UpdateOvertakeOffset(obstacle, nearestRoutePoint, nearestRouteRight, dt);

            // Адаптивный Look Ahead в зависимости от текущей скорости
            float effectiveLookAhead = Mathf.Clamp(
                lookAheadDistance + currentSpeed * lookAheadSpeedFactor,
                Mathf.Min(lookAheadDistance, maxLookAheadDistance),
                Mathf.Max(lookAheadDistance, maxLookAheadDistance)
            );

            if (!TrySamplePointAhead(
                nearestSegment,
                nearestT,
                effectiveLookAhead,
                transform.position.y,
                currentOvertakeOffset,
                out currentTarget))
            {
                vehicle.SetInput(0f, 0f, 1f, false);
                hasTarget = false;
                return;
            }

            hasTarget = true;

            // Перевод целевой точки в локальные координаты автомобиля
            Vector3 localTarget = transform.InverseTransformPoint(currentTarget);
            localTarget.y = 0f;

            float distanceSquared = localTarget.sqrMagnitude;
            if (distanceSquared < 0.01f)
            {
                vehicle.SetInput(0f, 0f, 0f, false);
                return;
            }

            // Pure Pursuit с согласованием с угловой скоростью VehicleController
            bool targetBehind = localTarget.z <= 0.1f;
            float steering;

            if (targetBehind)
            {
                steering = localTarget.x >= 0f ? 1f : -1f;
            }
            else
            {
                float curvature = 2f * localTarget.x / distanceSquared;
                float steeringAngleRad = Mathf.Atan(wheelBase * curvature);
                float maxSteeringAngleRad = maxSteeringAngle * Mathf.Deg2Rad;
                float clampedCurvature = Mathf.Tan(Mathf.Clamp(steeringAngleRad, -maxSteeringAngleRad, maxSteeringAngleRad)) / wheelBase;

                float effectiveSpeed = Mathf.Max(currentSpeed, vehicle.SteeringReferenceSpeed);
                float maxYawRateRad = Mathf.Max(0.1f, vehicle.MaxSteerDegreesPerSecond * Mathf.Deg2Rad);

                steering = Mathf.Clamp((effectiveSpeed * clampedCurvature) / maxYawRateRad, -1f, 1f);
            }

            // Предиктивный расчёт скорости с учётом предстоящих поворотов и тормозного пути
            float plannedCornerSpeed = CalculateUpcomingCornerSpeed(nearestSegment, nearestT, currentSpeed);

            // Лёгкое снижение скорости при сильном повороте руля
            float turnAmount = Mathf.InverseLerp(0.35f, 0.95f, Mathf.Abs(steering));
            float immediateCornerSpeed = Mathf.Lerp(cruiseSpeed, cornerSpeed, turnAmount);

            float baseDesiredSpeed = Mathf.Min(plannedCornerSpeed, immediateCornerSpeed);

            // Если автомобиль развёрнут против маршрута — сбрасываем скорость для компактного разворота
            if (targetBehind)
            {
                baseDesiredSpeed = Mathf.Min(baseDesiredSpeed, 7f);
            }

            float desiredSpeed = Mathf.Min(vehicle.MaxSpeed, baseDesiredSpeed * rubberBandSpeedMultiplier);

            // Реакция на препятствие прямо перед бампером
            if (obstacle.detected)
            {
                const float emergencyStopDistance = 2.2f;
                const float cautionDistance = 4.8f;

                if (obstacle.leftHit && !obstacle.rightHit)
                {
                    steering = Mathf.Clamp(steering + avoidanceSteerStrength, -1f, 1f);
                }
                else if (obstacle.rightHit && !obstacle.leftHit)
                {
                    steering = Mathf.Clamp(steering - avoidanceSteerStrength, -1f, 1f);
                }

                if (obstacle.closestDistance <= emergencyStopDistance && obstacle.centerHit)
                {
                    vehicle.SetInput(steering, 0f, 1f, false);

                    if (obstacle.playerAhead)
                    {
                        blockedTimer = 0f;
                        return;
                    }

                    UpdateStuckTimer(dt, localTarget, nearestRoutePoint);
                    return;
                }

                // Снижаем скорость только если препятствие действительно вплотную и перекрывает траекторию
                if (obstacle.closestDistance < cautionDistance && obstacle.centerHit)
                {
                    float clearanceFactor = Mathf.InverseLerp(emergencyStopDistance, cautionDistance, obstacle.closestDistance);
                    float safeFollowSpeed = Mathf.Lerp(
                        Mathf.Max(0f, obstacle.obstacleForwardSpeed - 1f),
                        desiredSpeed,
                        clearanceFactor
                    );

                    desiredSpeed = Mathf.Min(desiredSpeed, safeFollowSpeed);
                }
            }

            // Детекция застревания (например, если бот упёрся в барьер после столкновения)
            if (!obstacle.playerAhead && desiredSpeed > 2f && vehicle.SpeedMps < stuckSpeedThreshold)
            {
                UpdateStuckTimer(dt, localTarget, nearestRoutePoint);
                if (isRecovering)
                    return;
            }
            else if (vehicle.SpeedMps >= stuckSpeedThreshold * 1.5f)
            {
                blockedTimer = 0f;
            }

            desiredSpeedMps = desiredSpeed;
            float speedError = desiredSpeed - currentSpeed;

            // Компенсация воздушного сопротивления (Rigidbody.drag), чтобы бот точно держал целевую скорость
            float dragFeedforward = (speedError > -0.25f && vehicle.Acceleration > 0.1f)
                ? (vehicle.LinearDrag * currentSpeed) / vehicle.Acceleration
                : 0f;

            // Расчёт управляющего воздействия газа
            float throttle = Mathf.Clamp01(speedError / speedResponseRange + dragFeedforward) * testThrottle;

            // Расчёт управляющего воздействия тормоза
            float brake = speedError < -0.5f ? Mathf.Clamp01(-speedError / speedResponseRange) : 0f;

            // Обычное движение (задний ход разрешается только в режиме Recovery)
            vehicle.SetInput(steering, throttle, brake, false);
        }

        private void UpdateOvertakeOffset(
            ObstacleInfo obstacle,
            Vector3 nearestRoutePoint,
            Vector3 nearestRouteRight,
            float dt)
        {
            if (obstacle.detected && overtakeLateralOffset > 0.01f)
            {
                float targetOffset;

                if (obstacle.obstacleTransform != null)
                {
                    Vector3 toObstacle = Flatten(obstacle.obstacleTransform.position) - Flatten(nearestRoutePoint);
                    float obstacleSideOnTrack = Vector3.Dot(toObstacle, nearestRouteRight);

                    // Если соперник правее центра дороги — обгоняем слева, и наоборот
                    targetOffset = obstacleSideOnTrack >= 0f ? -overtakeLateralOffset : overtakeLateralOffset;
                }
                else if (obstacle.leftHit && !obstacle.rightHit)
                {
                    targetOffset = overtakeLateralOffset;
                }
                else
                {
                    targetOffset = -overtakeLateralOffset;
                }

                currentOvertakeOffset = Mathf.MoveTowards(currentOvertakeOffset, targetOffset, 18f * dt);
                overtakeHoldTimer = 0.8f;
            }
            else if (overtakeHoldTimer > 0f)
            {
                overtakeHoldTimer -= dt;
            }
            else
            {
                currentOvertakeOffset = Mathf.MoveTowards(currentOvertakeOffset, 0f, 5f * dt);
            }
        }

        private void UpdateStuckTimer(float dt, Vector3 localTarget, Vector3 nearestRoutePoint)
        {
            if (vehicle.SpeedMps < stuckSpeedThreshold)
            {
                blockedTimer += dt;
            }
            else
            {
                blockedTimer = 0f;
            }

            if (enableReverseRecovery && recoveryCooldownTimer <= 0f && blockedTimer >= stuckTime)
            {
                StartRecovery(localTarget, nearestRoutePoint);
            }
        }

        private float GetCurrentSensorDistance()
        {
            float speed = vehicle != null ? vehicle.SpeedMps : 0f;
            return Mathf.Clamp(
                minSensorDistance + speed * sensorSpeedFactor,
                minSensorDistance,
                maxSensorDistance
            );
        }

        /// <summary>
        /// Вычисляет безопасную скорость с учётом предстоящих поворотов на дистанции торможения
        /// </summary>
        private float CalculateUpcomingCornerSpeed(int startSegment, float startT, float currentSpeed)
        {
            int pointCount = circuit.WaypointCount;
            int segmentCount = circuit.IsClosedLoop ? pointCount : pointCount - 1;

            if (segmentCount < 2)
                return cruiseSpeed;

            Transform segStartWp = circuit.GetWaypoint(startSegment);
            Transform segEndWp = circuit.GetWaypoint(startSegment + 1);
            if (segStartWp == null || segEndWp == null)
                return cruiseSpeed;

            Vector3 currentPoint = Vector3.Lerp(Flatten(segStartWp.position), Flatten(segEndWp.position), startT);

            float effectiveBrake = Mathf.Max(1f, vehicle.BrakeDeceleration * cornerBrakingMargin);
            float previewDistance = Mathf.Max(25f, (currentSpeed * currentSpeed) / (2f * effectiveBrake) + 12f);

            float distanceTraveled = 0f;
            float plannedSpeed = cruiseSpeed;
            int currentSegment = startSegment;

            for (int step = 0; step < segmentCount; step++)
            {
                int nextVertexIndex = currentSegment + 1;
                if (!circuit.IsClosedLoop && nextVertexIndex >= pointCount - 1)
                    break;

                Transform prevWp = circuit.GetWaypoint(currentSegment);
                Transform vertexWp = circuit.GetWaypoint(nextVertexIndex);
                Transform nextWp = circuit.GetWaypoint(nextVertexIndex + 1);

                if (prevWp == null || vertexWp == null || nextWp == null)
                    break;

                Vector3 prevPos = Flatten(prevWp.position);
                Vector3 vertexPos = Flatten(vertexWp.position);
                Vector3 nextPos = Flatten(nextWp.position);

                distanceTraveled += Vector3.Distance(currentPoint, vertexPos);

                Vector3 incoming = vertexPos - prevPos;
                Vector3 outgoing = nextPos - vertexPos;

                if (incoming.sqrMagnitude > 0.0001f && outgoing.sqrMagnitude > 0.0001f)
                {
                    float turnAngle = Vector3.Angle(incoming, outgoing);
                    if (turnAngle > 5f)
                    {
                        float cornerFactor = Mathf.InverseLerp(8f, 45f, turnAngle);
                        float vertexTargetSpeed = Mathf.Lerp(cruiseSpeed, cornerSpeed, cornerFactor);

                        float brakingDistance = Mathf.Max(0f, distanceTraveled - cornerApexBuffer);
                        float maxEntrySpeed = Mathf.Sqrt(
                            vertexTargetSpeed * vertexTargetSpeed +
                            2f * effectiveBrake * brakingDistance
                        );

                        plannedSpeed = Mathf.Min(plannedSpeed, maxEntrySpeed);
                    }
                }

                if (distanceTraveled >= previewDistance)
                    break;

                currentSegment = circuit.IsClosedLoop
                    ? (currentSegment + 1) % segmentCount
                    : currentSegment + 1;

                currentPoint = vertexPos;
            }

            return plannedSpeed;
        }

        /// <summary>
        /// Проверяет препятствия тремя передними датчиками
        /// </summary>
        private ObstacleInfo DetectObstacle(float distance)
        {
            ObstacleInfo info = new ObstacleInfo
            {
                closestDistance = float.PositiveInfinity,
                obstacleForwardSpeed = cruiseSpeed
            };

            Vector3 origin = transform.position + Vector3.up * sensorHeight + transform.forward * sensorForwardOffset;
            Vector3 side = transform.right * sensorSideOffset;

            if (ProbeObstacle(origin - side, distance, out bool leftPlayer, out float leftDist, out float leftSpeed, out Transform leftTf))
            {
                info.detected = true;
                info.leftHit = true;
                info.playerAhead |= leftPlayer;
                if (leftDist < info.closestDistance)
                {
                    info.closestDistance = leftDist;
                    info.obstacleForwardSpeed = leftSpeed;
                    info.obstacleTransform = leftTf;
                }
            }

            if (ProbeObstacle(origin, distance, out bool centerPlayer, out float centerDist, out float centerSpeed, out Transform centerTf))
            {
                info.detected = true;
                info.centerHit = true;
                info.playerAhead |= centerPlayer;
                if (centerDist < info.closestDistance)
                {
                    info.closestDistance = centerDist;
                    info.obstacleForwardSpeed = centerSpeed;
                    info.obstacleTransform = centerTf;
                }
            }

            if (ProbeObstacle(origin + side, distance, out bool rightPlayer, out float rightDist, out float rightSpeed, out Transform rightTf))
            {
                info.detected = true;
                info.rightHit = true;
                info.playerAhead |= rightPlayer;
                if (rightDist < info.closestDistance)
                {
                    info.closestDistance = rightDist;
                    info.obstacleForwardSpeed = rightSpeed;
                    info.obstacleTransform = rightTf;
                }
            }

            return info;
        }

        /// <summary>
        /// Проверяет пространство вокруг начала датчика
        /// и вдоль направления его движения
        /// </summary>
        private bool ProbeObstacle(
            Vector3 origin,
            float distance,
            out bool isPlayer,
            out float hitDistance,
            out float obstacleForwardSpeed,
            out Transform obstacleTransform)
        {
            isPlayer = false;
            hitDistance = float.PositiveInfinity;
            obstacleForwardSpeed = 0f;
            obstacleTransform = null;

            // Проверяем объекты непосредственно перед датчиком
            Collider[] overlaps = Physics.OverlapSphere(origin, sensorRadius, obstacleMask, QueryTriggerInteraction.Ignore);

            bool vehicleDetected = false;

            foreach (Collider collider in overlaps)
            {
                if (!TryGetOtherVehicle(collider, out VehicleController otherVehicle))
                    continue;

                vehicleDetected = true;
                hitDistance = 0f;
                obstacleForwardSpeed = Mathf.Max(0f, otherVehicle.ForwardSpeedMps);
                obstacleTransform = otherVehicle.transform;
                isPlayer |= IsPlayerCollider(collider);
            }

            if (vehicleDetected)
                return true;

            // Проверяем пространство впереди автомобиля
            if (Physics.SphereCast(origin, sensorRadius, transform.forward, out RaycastHit hit, distance, obstacleMask, QueryTriggerInteraction.Ignore))
            {
                if (TryGetOtherVehicle(hit.collider, out VehicleController otherVehicle))
                {
                    hitDistance = hit.distance;
                    obstacleForwardSpeed = Mathf.Max(0f, otherVehicle.ForwardSpeedMps);
                    obstacleTransform = otherVehicle.transform;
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
        private bool TryGetOtherVehicle(Collider collider, out VehicleController otherVehicle)
        {
            otherVehicle = null;

            if (collider == null || IsOwnCollider(collider))
                return false;

            otherVehicle = collider.GetComponentInParent<VehicleController>();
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
        /// Начинает процедуру восстановления автомобиля с отворотом носа к трассе
        /// </summary>
        private void StartRecovery(Vector3 localTarget, Vector3 nearestRoutePoint)
        {
            isRecovering = true;

            recoveryTimer = reverseDuration;

            recoveryStartPosition = transform.position;
            recoveryStartForward = transform.forward;

            blockedTimer = 0f;
            currentOvertakeOffset = 0f;
            overtakeHoldTimer = 0f;

            // При движении назад поворот руля противоположен желаемому направлению разворота носа
            if (Mathf.Abs(localTarget.x) > 0.5f)
            {
                recoverySteering = localTarget.x > 0f ? -0.8f : 0.8f;
            }
            else
            {
                Vector3 localRouteCenter = transform.InverseTransformPoint(nearestRoutePoint);
                recoverySteering = localRouteCenter.x >= 0f ? -0.8f : 0.8f;
            }

            vehicle.SetRecoveryInput(recoverySteering, recoveryBrake);

            Debug.Log(
                "AI: Obstacle recovery started.",
                this
            );
        }

        /// <summary>
        /// Управляет движением назад при восстановлении
        /// </summary>
        private void UpdateRecovery(float dt)
        {
            recoveryTimer -= dt;

            Vector3 displacement = recoveryStartPosition - transform.position;
            displacement = Vector3.ProjectOnPlane(displacement, Vector3.up);

            Vector3 forward = Vector3.ProjectOnPlane(recoveryStartForward, Vector3.up).normalized;

            float reverseDistance = Vector3.Dot(displacement, forward);
            bool movedEnough = reverseDistance >= minimumReverseDistance;

            if (movedEnough || recoveryTimer <= 0f)
            {
                isRecovering = false;

                blockedTimer = 0f;
                recoveryCooldownTimer = recoveryCooldown;

                // Тормозим автомобиль после восстановления
                vehicle.SetInput(0f, 0f, 1f, false);

                if (movedEnough)
                {
                    Debug.Log(
                        $"AI: Recovery completed. Reversed {reverseDistance:F2} units.",
                        this
                    );
                }
                else
                {
                    Debug.LogWarning(
                        $"AI: Recovery finished early. Only moved {reverseDistance:F2} units.",
                        this
                    );
                }

                return;
            }

            // Продолжаем задний ход с выворотом к центру трассы
            vehicle.SetRecoveryInput(recoverySteering, recoveryBrake);
        }

        /// <summary>
        /// Находит ближайший сегмент маршрута, проекцию и вектор вправо вдоль трассы
        /// </summary>
        private bool TryFindNearestPointOnCircuit(
            Vector3 position,
            out int nearestSegment,
            out float nearestT,
            out Vector3 nearestPoint,
            out Vector3 nearestRight)
        {
            nearestSegment = -1;
            nearestT = 0f;
            nearestPoint = Vector3.zero;
            nearestRight = Vector3.right;

            if (circuit == null || circuit.WaypointCount < 2)
                return false;

            int pointCount = circuit.WaypointCount;
            int segmentCount = circuit.IsClosedLoop ? pointCount : pointCount - 1;

            Vector3 planarPosition = Flatten(position);
            float minDistanceSquared = float.PositiveInfinity;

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
                    nearestPoint = new Vector3(projection.x, position.y, projection.z);

                    Vector3 segDir = segment / Mathf.Sqrt(segmentLengthSquared);
                    nearestRight = new Vector3(segDir.z, 0f, -segDir.x);
                }
            }

            return nearestSegment >= 0;
        }

        /// <summary>
        /// Продвигается вперёд по маршруту на заданное расстояние Look Ahead с боковым смещением для обгона
        /// </summary>
        private bool TrySamplePointAhead(
            int startSegment,
            float startT,
            float lookAhead,
            float targetY,
            float lateralOffset,
            out Vector3 target)
        {
            target = Vector3.zero;

            int pointCount = circuit.WaypointCount;
            int segmentCount = circuit.IsClosedLoop ? pointCount : pointCount - 1;

            Transform segStartWp = circuit.GetWaypoint(startSegment);
            Transform segEndWp = circuit.GetWaypoint(startSegment + 1);
            if (segStartWp == null || segEndWp == null)
                return false;

            Vector3 segmentStart = Vector3.Lerp(Flatten(segStartWp.position), Flatten(segEndWp.position), startT);
            float remainingDistance = lookAhead;
            int currentSegment = startSegment;

            for (int step = 0; step < segmentCount; step++)
            {
                Transform nextWaypoint = circuit.GetWaypoint(currentSegment + 1);
                if (nextWaypoint == null)
                    return false;

                Vector3 segmentEnd = Flatten(nextWaypoint.position);
                Vector3 segmentVec = segmentEnd - segmentStart;
                float segmentLength = segmentVec.magnitude;

                if (segmentLength > 0.0001f)
                {
                    if (remainingDistance <= segmentLength)
                    {
                        float t = remainingDistance / segmentLength;
                        Vector3 point = Vector3.Lerp(segmentStart, segmentEnd, t);

                        if (Mathf.Abs(lateralOffset) > 0.01f)
                        {
                            Vector3 segDir = segmentVec / segmentLength;
                            Vector3 segRight = new Vector3(segDir.z, 0f, -segDir.x);
                            point += segRight * lateralOffset;
                        }

                        point.y = targetY;
                        target = point;
                        return true;
                    }

                    remainingDistance -= segmentLength;
                }

                if (!circuit.IsClosedLoop && currentSegment == segmentCount - 1)
                {
                    target = segmentEnd;
                    target.y = targetY;
                    return true;
                }

                currentSegment = (currentSegment + 1) % segmentCount;
                segmentStart = segmentEnd;
            }

            return false;
        }

        private static Vector3 Flatten(Vector3 position)
        {
            return new Vector3(position.x, 0f, position.z);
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
                Gizmos.DrawSphere(currentTarget, 0.4f);
                Gizmos.DrawLine(transform.position, currentTarget);
            }

            Vector3 origin = transform.position + Vector3.up * sensorHeight + transform.forward * sensorForwardOffset;
            Vector3 side = transform.right * sensorSideOffset;
            float distance = Application.isPlaying ? GetCurrentSensorDistance() : maxSensorDistance;

            Gizmos.color = Color.red;

            // Левый датчик
            Gizmos.DrawLine(origin - side, origin - side + transform.forward * distance);
            Gizmos.DrawWireSphere(origin - side + transform.forward * distance, sensorRadius);

            // Центральный датчик
            Gizmos.DrawLine(origin, origin + transform.forward * distance);
            Gizmos.DrawWireSphere(origin + transform.forward * distance, sensorRadius);

            // Правый датчик
            Gizmos.DrawLine(origin + side, origin + side + transform.forward * distance);
            Gizmos.DrawWireSphere(origin + side + transform.forward * distance, sensorRadius);
        }
    }
}
