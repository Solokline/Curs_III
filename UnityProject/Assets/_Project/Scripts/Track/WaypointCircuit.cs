
using System;
using System.Collections.Generic;
using UnityEngine;

namespace GameAI.Track
{
    /// <summary>
    /// Хранит маршрут гоночной трассы,
    /// состоящий из последовательности Waypoints
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class WaypointCircuit : MonoBehaviour
    {
        [Header("Route Settings")]

        [SerializeField]
        private Transform[] waypoints = Array.Empty<Transform>();

        [SerializeField]
        private bool closedLoop = true;

        [Header("Visualization")]

        [SerializeField, Min(0.05f)]
        private float gizmoRadius = 0.35f;

        [SerializeField]
        private Color pathColor = Color.cyan;

        public int WaypointCount => waypoints == null ? 0 : waypoints.Length;

        public bool IsClosedLoop => closedLoop;

        private void Awake()
        {
            CollectWaypoints();
        }

        private void OnValidate()
        {
            CollectWaypoints();
        }

        /// <summary>
        /// Получает дочерние объекты и сортирует их по имени
        /// </summary>
        [ContextMenu("Collect Waypoints From Children")]
        private void CollectWaypoints()
        {
            List<Transform> points = new List<Transform>();

            for (int i = 0; i < transform.childCount; i++)
            {
                points.Add(transform.GetChild(i));
            }

            points.Sort((a, b) => string.CompareOrdinal(a.name, b.name));

            waypoints = points.ToArray();
        }

        /// <summary>
        /// Возвращает контрольную точку по индексу
        /// </summary>
        public Transform GetWaypoint(int index)
        {
            if (WaypointCount == 0)
                return null;

            if (closedLoop)
            {
                index = (index % WaypointCount + WaypointCount) % WaypointCount;
            }
            else
            {
                index = Mathf.Clamp(index, 0, WaypointCount - 1);
            }

            return waypoints[index];
        }

        /// <summary>
        /// Возвращает индекс следующей точки маршрута
        /// </summary>
        public int GetNextIndex(int currentIndex)
        {
            if (WaypointCount == 0)
                return -1;

            if (currentIndex < 0 || currentIndex >= WaypointCount)
                return 0;

            if (currentIndex + 1 < WaypointCount)
                return currentIndex + 1;

            return closedLoop ? 0 : WaypointCount - 1;
        }

        /// <summary>
        /// Вычисляет общую длину маршрута
        /// </summary>
        public float CalculateTotalLength()
        {
            if (WaypointCount < 2)
                return 0f;

            float totalLength = 0f;

            for (int i = 0; i < WaypointCount - 1; i++)
            {
                Transform current = waypoints[i];
                Transform next = waypoints[i + 1];

                if (current == null || next == null)
                    continue;

                totalLength += Vector3.Distance(current.position, next.position);
            }

            if (closedLoop)
            {
                totalLength += Vector3.Distance(waypoints[WaypointCount - 1].position, waypoints[0].position);
            }

            return totalLength;
        }

        /// <summary>
        /// Отображает маршрут в окне Scene
        /// </summary>
        private void OnDrawGizmos()
        {
            if (waypoints == null ||
                waypoints.Length != transform.childCount)
            {
                CollectWaypoints();
            }

            if (WaypointCount == 0)
                return;

            Gizmos.color = pathColor;

            for (int i = 0; i < WaypointCount; i++)
            {
                Transform current = waypoints[i];

                if (current == null)
                    continue;

                Gizmos.DrawSphere(current.position,gizmoRadius);

                int nextIndex = i + 1;

                if (nextIndex >= WaypointCount)
                {
                    if (!closedLoop)
                        continue;

                    nextIndex = 0;
                }

                Transform next = waypoints[nextIndex];

                if (next != null)
                {
                    Gizmos.DrawLine(current.position,next.position);
                }
            }
        }
        [ContextMenu("Log Circuit Length")]
        private void LogCircuitLength()
        {
            Debug.Log(
                $"Waypoint count: {WaypointCount}, " +
                $"Circuit length: {CalculateTotalLength():F2} units"
            );
        }
    }

}
