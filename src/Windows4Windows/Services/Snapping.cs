using System;
using System.Collections.Generic;
using System.Windows;

namespace Windows4Windows.Services
{
    /// <summary>Calculs d'aimantation : grille des icônes et alignement des zones.</summary>
    public static class Snapping
    {
        /// <summary>Taille d'une case d'icône (largeur et hauteur), marges comprises.</summary>
        public const double Cell = 80;

        /// <summary>
        /// Espace hors icônes dans une zone : bordure + marges + barre de défilement fine (horizontal),
        /// et barre de titre en plus (vertical).
        /// </summary>
        public const double PaddingX = 10 + 8;
        public const double PaddingY = 28 + 10;

        /// <summary>Distance à partir de laquelle une zone est attirée par un bord.</summary>
        public const double Distance = 14;

        /// <summary>Écart laissé entre deux zones collées côte à côte.</summary>
        public const double Gap = 8;

        public static double SnapWidth(double width) =>
            Math.Max(1, Math.Round((width - PaddingX) / Cell)) * Cell + PaddingX;

        /// <param name="extra">Hauteur supplémentaire, par exemple le champ de recherche quand il est affiché.</param>
        public static double SnapHeight(double height, double extra = 0) =>
            Math.Max(1, Math.Round((height - PaddingY - extra) / Cell)) * Cell + PaddingY + extra;

        /// <summary>
        /// Ajuste la position proposée (<paramref name="left"/>, <paramref name="top"/>) d'une zone de taille
        /// <paramref name="size"/> pour l'aligner sur les bords de l'écran et des autres zones.
        /// </summary>
        public static Point SnapPosition(double left, double top, Size size, IEnumerable<Rect> others, IEnumerable<Rect> screens)
        {
            var xs = new List<(double line, bool forLeftEdge)>();
            var ys = new List<(double line, bool forTopEdge)>();

            foreach (var screen in screens)
            {
                xs.Add((screen.Left, true));
                xs.Add((screen.Right, false));
                ys.Add((screen.Top, true));
                ys.Add((screen.Bottom, false));
            }
            foreach (var other in others)
            {
                // Mêmes bords alignés.
                xs.Add((other.Left, true));
                xs.Add((other.Right, false));
                ys.Add((other.Top, true));
                ys.Add((other.Bottom, false));
                // Zones collées côte à côte, avec un petit écart.
                xs.Add((other.Right + Gap, true));
                xs.Add((other.Left - Gap, false));
                ys.Add((other.Bottom + Gap, true));
                ys.Add((other.Top - Gap, false));
            }

            return new Point(
                Best(left, size.Width, xs),
                Best(top, size.Height, ys));
        }

        private static double Best(double start, double length, List<(double line, bool forStart)> lines)
        {
            var best = start;
            var bestDistance = Distance;
            foreach (var (line, forStart) in lines)
            {
                var candidate = forStart ? line : line - length;
                var distance = Math.Abs(candidate - start);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = candidate;
                }
            }
            return best;
        }
    }
}
