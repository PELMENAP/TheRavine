using System.Collections.Generic;
using UnityEngine;

namespace TheRavine.Extensions
{
    public static class PointCloudRecognizerPlus
    {
        private const float SpatialWeight = 0.7f;
        private const float AngleWeight = 0.3f;

        private static readonly bool[] matched = new bool[Gesture.SAMPLING_RESOLUTION];

        public static Result Classify(Gesture candidate, IReadOnlyList<Gesture> trainingSet)
        {
            if (trainingSet == null || trainingSet.Count == 0)
                return new Result("No match", 0.0f);

            float minDistance = float.MaxValue;
            string gestureClass = "";

            for (int g = 0; g < trainingSet.Count; g++)
            {
                Gesture template = trainingSet[g];
                float dist = CloudDistance(candidate.Points, candidate.Theta, template.Points, template.Theta, minDistance);
                if (dist < minDistance)
                {
                    minDistance = dist;
                    gestureClass = template.Name;
                }
            }

            return new Result(
                string.IsNullOrEmpty(gestureClass) ? "No match" : gestureClass,
                Mathf.Max((minDistance - 2.0f) / -2.0f, 0.0f)
            );
        }

        private static float CloudDistance(
            Point[] points1, float[] theta1,
            Point[] points2, float[] theta2,
            float bestDistance)
        {
            int n = points1.Length;
            float invN = 1f / n;
            float weight = 1f;
            float sum = 0f;
            System.Array.Clear(matched, 0, n);

            for (int i = 0; i < n; i++, weight -= invN)
            {
                float qx = points1[i].X;
                float qy = points1[i].Y;
                float qt = theta1[i];

                float minDist = float.MaxValue;
                int nearest = 0;

                for (int j = 0; j < n; j++)
                {
                    float dx = qx - points2[j].X;
                    float dy = qy - points2[j].Y;
                    float dt = qt - theta2[j];

                    float dist =
                        SpatialWeight * (dx * dx + dy * dy) +
                        AngleWeight   * (dt * dt);

                    if (dist < minDist)
                    {
                        minDist = dist;
                        nearest = j;
                    }
                }
                matched[nearest] = true;

                sum += weight * minDist;

                if (sum >= bestDistance)
                    return sum;
            }

            // Template points nothing was matched to count as well, else a line would fit any shape that contains it.
            for (int j = 0; j < n; j++)
            {
                if (matched[j]) continue;

                float minDist = float.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    float dx = points1[i].X - points2[j].X;
                    float dy = points1[i].Y - points2[j].Y;
                    float dt = theta1[i] - theta2[j];
                    minDist = Mathf.Min(minDist, SpatialWeight * (dx * dx + dy * dy) + AngleWeight * (dt * dt));
                }

                sum += minDist;
                if (sum >= bestDistance)
                    return sum;
            }

            return sum;
        }
    }

    public readonly struct Point
    {
        public readonly float X, Y;
        public readonly int StrokeID;

        public Point(float x, float y, int strokeId)
        {
            X = x;
            Y = y;
            StrokeID = strokeId;
        }
    }

    public readonly struct Result
    {
        public readonly string GestureClass;
        public readonly float Score;

        public Result(string gestureClass, float score)
        {
            GestureClass = gestureClass;
            Score = score;
        }
    }

    public static class Geometry
    {
        public static float SqrEuclideanDistance(Point a, Point b)
        {
            float dx = a.X - b.X;
            float dy = a.Y - b.Y;
            return dx * dx + dy * dy;
        }
    }
}