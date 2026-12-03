using System;
using System.ComponentModel;
using System.Globalization;
using System.Reactive.Linq;
using System.Xml.Serialization;
using Bonsai;
using OpenTK;

namespace UclOpenFreeingVisionBenchmark
{
    /// <summary>
    /// Specifies which way the marker's +x axis points along the line joining its left and right symbols.
    /// </summary>
    public enum MarkerXDirection
    {
        /// <summary>+x points from the left symbol to the right symbol.</summary>
        LeftToRight,

        /// <summary>+x points from the right symbol to the left symbol.</summary>
        RightToLeft
    }

    /// <summary>
    /// The pose of a marker relative to the calibrated arena (plane) frame, and the same pose in the camera frame.
    /// </summary>
    /// <remarks>
    /// The marker frame follows scripts/generate_tracking_marker.py and the Aruco convention: origin at the marker
    /// centre, +x towards the right symbol, +y towards the top edge, +z out of the marker (towards the camera).
    /// The arena frame follows scripts/generate_calibration_sheet.py: +z out of the sheet, towards the camera.
    /// </remarks>
    public class MarkerPose
    {
        /// <summary>The marker origin in the arena frame, in the units of the fit (e.g. metres).</summary>
        public Vector3d Position { get; set; }

        /// <summary>
        /// The in-plane heading in radians, in (-π, π]: the angle of the marker's +x axis, projected onto the arena
        /// XY plane, measured anticlockwise from the arena +x axis (towards +y).
        /// </summary>
        public double Heading { get; set; }

        /// <summary>
        /// The angle in radians between the marker's +z axis and the arena +z axis. Always 0 for a pose computed
        /// from two plane points, which assumes the marker lies flat.
        /// </summary>
        public double Tilt { get; set; }

        /// <summary>
        /// The 3x3 rotation, row-major, mapping marker-frame directions into the arena frame. Its columns are the
        /// marker's x, y and z axes expressed in the arena frame.
        /// </summary>
        [XmlIgnore]
        public double[,] Rotation { get; set; }

        /// <summary>
        /// The marker-to-arena transform in OpenTK's row-vector convention:
        /// <c>Vector3.TransformPosition(markerPoint, Transform) ≈ arenaPoint</c>.
        /// </summary>
        public Matrix4 Transform { get; set; }

        /// <summary>The marker origin in the camera frame of the fit.</summary>
        public Vector3d CameraPosition { get; set; }

        /// <summary>
        /// The marker-to-camera transform in OpenTK's row-vector convention, directly comparable with the output of
        /// Bonsai.Aruco MarkerViewMatrix when the fit was computed in the OpenGL convention.
        /// </summary>
        public Matrix4 CameraTransform { get; set; }

        /// <summary>
        /// For a pose computed from two points, the measured distance between them (compare against the printed
        /// spacing, 2 × the marker generator's --offset, as a check on scale and height). NaN otherwise.
        /// </summary>
        public double Separation { get; set; }

        /// <summary>False if the inputs were invalid (e.g. a point was not detected). Values are NaN when invalid.</summary>
        public bool Valid { get; set; }

        /// <summary>The heading in degrees.</summary>
        [XmlIgnore]
        public double HeadingDegrees
        {
            get { return Heading * 180.0 / Math.PI; }
        }

        internal static MarkerPose Invalid()
        {
            var nan = double.NaN;
            var nanVector = new Vector3d(nan, nan, nan);
            var f = float.NaN;
            var nanMatrix = new Matrix4(f, f, f, f, f, f, f, f, f, f, f, f, f, f, f, f);
            return new MarkerPose
            {
                Position = nanVector,
                Heading = nan,
                Tilt = nan,
                Rotation = new double[,] { { nan, nan, nan }, { nan, nan, nan }, { nan, nan, nan } },
                Transform = nanMatrix,
                CameraPosition = nanVector,
                CameraTransform = nanMatrix,
                Separation = nan,
                Valid = false
            };
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "MarkerPose(Position=({0:G4}, {1:G4}, {2:G4}), Heading={3:F2}°, Tilt={4:F2}°, Valid={5})",
                Position.X, Position.Y, Position.Z, HeadingDegrees, Tilt * 180.0 / Math.PI, Valid);
        }
    }

    /// <summary>
    /// Computes the pose of a marker in the arena frame, either from its left and right symbols projected onto the
    /// plane, or from a Bonsai.Aruco marker view matrix, so that the two can be compared directly.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Two-point input: (left, right, fit), where left and right are <see cref="ProjectToPlane"/> results for the
    /// marker's left and right symbols (projected with the marker's height) and fit is the <see cref="RigidFit"/>
    /// they were projected with. The origin is their midpoint (the centre symbol), +x points from left to right
    /// (or right to left, see <see cref="ComputeMarkerPose.XDirection"/>), and +z is the arena normal, i.e. the
    /// marker is assumed to lie flat on the plane.
    /// </para>
    /// <para>
    /// View-matrix input: (MarkerViewMatrix, fit). The marker-to-camera matrix is expressed in the arena frame using
    /// the fit, giving a full 3D rotation; <see cref="MarkerPose.Heading"/> is the in-plane heading of its +x axis.
    /// The fit must have been computed in the same camera frame as the view matrix (true for the ArenaFit built
    /// from MarkerViewMatrix / ExtrinsicsTransform).
    /// </para>
    /// <para>
    /// The comparison only makes sense if the Aruco marker's axes line up with the tracking marker's (+x towards
    /// the right symbol). Otherwise, expect a constant offset in heading and position.
    /// </para>
    /// </remarks>
    [Combinator]
    [Description("Computes a marker's pose in the arena frame from its projected left/right points, or from an Aruco MarkerViewMatrix.")]
    [WorkflowElementCategory(ElementCategory.Transform)]
    public class ComputeMarkerPose
    {
        const double MinSeparation = 1e-9;

        [Description("The direction of the marker's +x axis for the two-point input: from the left symbol to the right symbol, or the reverse. Reversing it rotates the pose by 180 degrees about the arena normal. Ignored for the view-matrix input.")]
        public MarkerXDirection XDirection { get; set; }

        public IObservable<MarkerPose> Process(IObservable<Tuple<PlaneProjection, PlaneProjection, RigidFit>> source)
        {
            return source.Select(input => FromPoints(input.Item1, input.Item2, input.Item3, XDirection));
        }

        // Shape produced by Zip(left, right) followed by WithLatestFrom(fit).
        public IObservable<MarkerPose> Process(IObservable<Tuple<Tuple<PlaneProjection, PlaneProjection>, RigidFit>> source)
        {
            return source.Select(input => FromPoints(input.Item1.Item1, input.Item1.Item2, input.Item2, XDirection));
        }

        public IObservable<MarkerPose> Process(IObservable<Tuple<Matrix4, RigidFit>> source)
        {
            return source.Select(input => FromViewMatrix(input.Item1, input.Item2));
        }

        internal static MarkerPose FromPoints(PlaneProjection left, PlaneProjection right, RigidFit fit, MarkerXDirection xDirection = MarkerXDirection.LeftToRight)
        {
            if (fit == null || left == null || right == null || !left.Valid || !right.Valid)
            {
                return MarkerPose.Invalid();
            }

            var l = left.PlanePosition;
            var r = right.PlanePosition;
            var sign = xDirection == MarkerXDirection.RightToLeft ? -1.0 : 1.0;
            var dx = sign * (r.X - l.X);
            var dy = sign * (r.Y - l.Y);
            if (Math.Sqrt(dx * dx + dy * dy) < MinSeparation)
            {
                return MarkerPose.Invalid();
            }

            var heading = Math.Atan2(dy, dx);
            var c = Math.Cos(heading);
            var s = Math.Sin(heading);
            var rotation = new double[,]
            {
                { c, -s, 0 },
                { s,  c, 0 },
                { 0,  0, 1 }
            };
            var position = 0.5 * (l + r);

            var pose = Create(rotation, position, fit);
            pose.Separation = (r - l).Length;
            return pose;
        }

        internal static MarkerPose FromViewMatrix(Matrix4 view, RigidFit fit)
        {
            if (fit == null || float.IsNaN(view.M11) || float.IsNaN(view.M41))
            {
                return MarkerPose.Invalid();
            }

            // Row-vector convention: rows 1-3 are the marker axes in the camera frame, row 4 is the origin.
            var cameraRotation = new double[3, 3];
            for (int axis = 0; axis < 3; axis++)
            {
                for (int component = 0; component < 3; component++)
                {
                    cameraRotation[component, axis] = view[axis, component];
                }
            }
            var cameraPosition = new Vector3d(view.M41, view.M42, view.M43);

            // Marker -> arena: R = R_fit^T · R_camera, origin = fit^-1(camera origin).
            var f = fit.Rotation;
            var rotation = new double[3, 3];
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    rotation[i, j] = f[0, i] * cameraRotation[0, j] + f[1, i] * cameraRotation[1, j] + f[2, i] * cameraRotation[2, j];
                }
            }

            return Create(rotation, fit.ToReference(cameraPosition), fit);
        }

        static MarkerPose Create(double[,] rotation, Vector3d position, RigidFit fit)
        {
            // Marker -> camera: R_c = R_fit · R, origin = fit(position).
            var f = fit.Rotation;
            var cameraRotation = new double[3, 3];
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    cameraRotation[i, j] = f[i, 0] * rotation[0, j] + f[i, 1] * rotation[1, j] + f[i, 2] * rotation[2, j];
                }
            }
            var cameraPosition = fit.ToMeasured(position);

            return new MarkerPose
            {
                Position = position,
                Heading = Math.Atan2(rotation[1, 0], rotation[0, 0]),
                Tilt = Math.Acos(Math.Max(-1.0, Math.Min(1.0, rotation[2, 2]))),
                Rotation = rotation,
                Transform = RigidFit.ToMatrix4(rotation, position),
                CameraPosition = cameraPosition,
                CameraTransform = RigidFit.ToMatrix4(cameraRotation, cameraPosition),
                Separation = double.NaN,
                Valid = true
            };
        }
    }
}
