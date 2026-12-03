using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using Bonsai;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenTK;

namespace UclOpenFreeingVisionBenchmark
{
    /// <summary>
    /// Reads and writes <see cref="RigidFit"/> values as JSON.
    /// </summary>
    /// <remarks>
    /// The file stores the rotation matrix (row-major, "rotation": [[r00, r01, r02], ...]), the translation and the
    /// fit diagnostics. "rotationVector" and "normal" are also written for reference, but on load all derived
    /// fields (RotationVector, Normal, Transform, InverseTransform) are recomputed from rotation and translation.
    /// </remarks>
    static class RigidFitFile
    {
        const double OrthonormalTolerance = 1e-6;

        public static void Write(string fileName, RigidFit fit)
        {
            if (fit == null) throw new ArgumentNullException("fit");
            var r = fit.Rotation;
            if (r == null || r.GetLength(0) != 3 || r.GetLength(1) != 3)
            {
                throw new InvalidOperationException("The fit has no 3x3 Rotation matrix to save.");
            }

            var json = new JObject
            {
                { "rotation", new JArray(
                    Enumerable.Range(0, 3).Select(row => new JArray(r[row, 0], r[row, 1], r[row, 2]))) },
                { "translation", ToArray(fit.Translation) },
                { "rotationVector", ToArray(fit.RotationVector) },
                { "normal", ToArray(fit.Normal) },
                { "residuals", fit.Residuals != null ? new JArray(fit.Residuals) : new JArray() },
                { "rmsResidual", fit.RmsResidual },
                { "maxResidual", fit.MaxResidual },
                { "scaleRatio", fit.ScaleRatio }
            };

            var directory = Path.GetDirectoryName(Path.GetFullPath(fileName));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            // Write to a temporary file first so a crash mid-write never leaves a truncated calibration behind.
            var tempFileName = fileName + ".tmp";
            File.WriteAllText(tempFileName, json.ToString(Formatting.Indented));
            if (File.Exists(fileName)) File.Delete(fileName);
            File.Move(tempFileName, fileName);
        }

        public static RigidFit Read(string fileName)
        {
            var json = JObject.Parse(File.ReadAllText(fileName));

            var rows = json["rotation"] as JArray;
            if (rows == null || rows.Count != 3 || rows.Any(row => !(row is JArray) || ((JArray)row).Count != 3))
            {
                throw new InvalidOperationException(string.Format("'{0}' does not contain a 3x3 'rotation' array.", fileName));
            }

            var rotation = new double[3, 3];
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    rotation[i, j] = (double)rows[i][j];
                }
            }
            CheckOrthonormal(rotation, fileName);

            var translation = json["translation"] as JArray;
            if (translation == null || translation.Count != 3)
            {
                throw new InvalidOperationException(string.Format("'{0}' does not contain a 3-element 'translation' array.", fileName));
            }

            var fit = RigidFit.Create(rotation, ToVector(translation));
            var residuals = json["residuals"] as JArray;
            fit.Residuals = residuals != null ? residuals.Select(x => (double)x).ToArray() : new double[0];
            fit.RmsResidual = ReadDouble(json, "rmsResidual");
            fit.MaxResidual = ReadDouble(json, "maxResidual");
            fit.ScaleRatio = ReadDouble(json, "scaleRatio");
            return fit;
        }

        static void CheckOrthonormal(double[,] r, string fileName)
        {
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    var dot = r[0, i] * r[0, j] + r[1, i] * r[1, j] + r[2, i] * r[2, j];
                    if (Math.Abs(dot - (i == j ? 1.0 : 0.0)) > OrthonormalTolerance)
                    {
                        throw new InvalidOperationException(string.Format("The 'rotation' in '{0}' is not a rotation matrix.", fileName));
                    }
                }
            }
        }

        static double ReadDouble(JObject json, string name)
        {
            var token = json[name];
            return token != null && token.Type != JTokenType.Null ? (double)token : double.NaN;
        }

        static JArray ToArray(Vector3d v)
        {
            return new JArray(v.X, v.Y, v.Z);
        }

        static Vector3d ToVector(JArray a)
        {
            return new Vector3d((double)a[0], (double)a[1], (double)a[2]);
        }
    }

    /// <summary>
    /// Saves each <see cref="RigidFit"/> in the sequence to a JSON file, overwriting it, so the file always holds
    /// the most recent fit.
    /// </summary>
    [Description("Saves each RigidFit in the sequence to a JSON file, overwriting the previous contents.")]
    public class SaveRigidFit : Sink<RigidFit>
    {
        [FileNameFilter("JSON files (*.json)|*.json|All files (*.*)|*.*")]
        [Editor("Bonsai.Design.SaveFileNameEditor, Bonsai.Design", DesignTypes.UITypeEditor)]
        [Description("The name of the JSON file to write the fit to.")]
        public string FileName { get; set; }

        public override IObservable<RigidFit> Process(IObservable<RigidFit> source)
        {
            return source.Do(fit =>
            {
                var fileName = FileName;
                if (string.IsNullOrEmpty(fileName))
                {
                    throw new InvalidOperationException("A valid FileName must be specified.");
                }
                RigidFitFile.Write(fileName, fit);
            });
        }
    }

    /// <summary>
    /// Loads a <see cref="RigidFit"/> previously written by <see cref="SaveRigidFit"/>.
    /// </summary>
    [Combinator]
    [Description("Loads a RigidFit from a JSON file written by SaveRigidFit.")]
    [WorkflowElementCategory(ElementCategory.Source)]
    public class LoadRigidFit
    {
        [FileNameFilter("JSON files (*.json)|*.json|All files (*.*)|*.*")]
        [Editor("Bonsai.Design.OpenFileNameEditor, Bonsai.Design", DesignTypes.UITypeEditor)]
        [Description("The name of the JSON file to read the fit from.")]
        public string FileName { get; set; }

        /// <summary>Loads the fit once, when the workflow starts.</summary>
        public IObservable<RigidFit> Generate()
        {
            return Observable.Defer(() => Observable.Return(Load()));
        }

        /// <summary>Loads the fit each time the source emits, e.g. to reload after a re-calibration.</summary>
        public IObservable<RigidFit> Generate<TSource>(IObservable<TSource> source)
        {
            return source.Select(_ => Load());
        }

        RigidFit Load()
        {
            var fileName = FileName;
            if (string.IsNullOrEmpty(fileName))
            {
                throw new InvalidOperationException("A valid FileName must be specified.");
            }
            return RigidFitFile.Read(fileName);
        }
    }
}
