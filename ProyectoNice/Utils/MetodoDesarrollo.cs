namespace ProyectoNice.Utils
{
    /// <summary>
    ///     Curva guia vista en planta. Convierte un punto del modelo en abscisa
    ///     (longitud medida sobre la curva) y distancia lateral a la curva.
    /// </summary>
    public sealed class EjeDesarrollo
    {
        private readonly List<XYZ> puntos = new List<XYZ>();
        private readonly List<double> acumulado = new List<double>();

        /// <summary>Longitud de la curva en planta (pies).</summary>
        public double Longitud { get; }

        public EjeDesarrollo(Curve guia) : this(MetodoDesarrollo.Muestrear(guia))
        {
        }

        /// <summary>Eje a partir de una polilinea ordenada; se usa solo su proyeccion en planta.</summary>
        public EjeDesarrollo(IList<XYZ> polilinea)
        {
            foreach (XYZ p in polilinea)
            {
                var plano = new XYZ(p.X, p.Y, 0);
                if (puntos.Count > 0 && plano.DistanceTo(puntos[puntos.Count - 1]) < 1e-6) continue;
                acumulado.Add(puntos.Count == 0 ? 0 : acumulado[acumulado.Count - 1] + plano.DistanceTo(puntos[puntos.Count - 1]));
                puntos.Add(plano);
            }

            //Guia vertical o de un solo punto: longitud cero, la herramienta avisa antes de cortar
            if (puntos.Count == 1)
            {
                puntos.Add(puntos[0]);
                acumulado.Add(0);
            }

            Longitud = acumulado.Count == 0 ? 0 : acumulado[acumulado.Count - 1];
        }

        /// <summary>
        ///     Abscisa y distancia lateral de un punto. La lateral es positiva a la derecha del
        ///     sentido de avance. Fuera de los extremos la curva se prolonga recta.
        /// </summary>
        public void Proyectar(XYZ punto, out double abscisa, out double lateral)
        {
            var p = new XYZ(punto.X, punto.Y, 0);
            double mejor = double.MaxValue;
            abscisa = 0;
            lateral = 0;

            int ultimo = puntos.Count - 2;
            for (int i = 0; i <= ultimo; i++)
            {
                XYZ a = puntos[i];
                XYZ ab = puntos[i + 1] - a;
                double largo = ab.GetLength();
                if (largo < 1e-9) continue;

                XYZ direccion = ab / largo;
                double t = (p - a).DotProduct(direccion);
                if (i > 0 && t < 0) t = 0;
                if (i < ultimo && t > largo) t = largo;

                XYZ pie = a + direccion * t;
                double distancia = pie.DistanceTo(p);
                if (distancia >= mejor) continue;

                mejor = distancia;
                abscisa = acumulado[i] + t;
                lateral = (p - pie).DotProduct(new XYZ(direccion.Y, -direccion.X, 0));
            }
        }
    }

    public static class MetodoDesarrollo
    {
        /// <summary>Puntos de una curva: los extremos si es recta, puntos cada ~0.3 pies si es curva.</summary>
        public static List<XYZ> Muestrear(Curve curva)
        {
            if (curva is Line) return new List<XYZ> { curva.GetEndPoint(0), curva.GetEndPoint(1) };

            int tramos = Math.Max(50, Math.Min(600, (int)Math.Ceiling(curva.Length / 0.3)));
            var puntos = new List<XYZ>();
            for (int i = 0; i <= tramos; i++) puntos.Add(curva.Evaluate((double)i / tramos, true));
            return puntos;
        }

        /// <summary>
        ///     Curvas de un elemento que sirve de guia: lineas de modelo o de detalle, ejes (rejillas),
        ///     y familias o formas directas hechas de lineas, como los ejes que trae SOFiSTiK.
        /// </summary>
        public static List<Curve> CurvasGuia(Element elemento)
        {
            switch (elemento)
            {
                case CurveElement linea:
                    return new List<Curve> { linea.GeometryCurve };
                case Grid eje:
                    return new List<Curve> { eje.Curve };
                case MultiSegmentGrid ejeQuebrado:
                    return ejeQuebrado.GetGridIds().Select(id => (elemento.Document.GetElement(id) as Grid)?.Curve)
                        .Where(c => c != null).ToList();
            }

            //Primero las lineas visibles; si no hay, tambien las ocultas (lineas de referencia de la familia)
            foreach (bool ocultas in new[] { false, true })
            {
                var curvas = new List<Curve>();
                GeometryElement geometria = elemento.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = ocultas });
                if (geometria != null) RecolectarCurvas(geometria, curvas);
                if (curvas.Count > 0) return curvas;
            }

            return new List<Curve>();
        }

        private static void RecolectarCurvas(GeometryElement geometria, List<Curve> curvas)
        {
            foreach (GeometryObject objeto in geometria)
            {
                if (objeto is Curve curva && curva.IsBound)
                    curvas.Add(curva);
                else if (objeto is PolyLine polilinea)
                {
                    IList<XYZ> vertices = polilinea.GetCoordinates();
                    for (int i = 0; i + 1 < vertices.Count; i++)
                        if (vertices[i].DistanceTo(vertices[i + 1]) > 1e-6) curvas.Add(Line.CreateBound(vertices[i], vertices[i + 1]));
                }
                else if (objeto is GeometryInstance instancia)
                    RecolectarCurvas(instancia.GetInstanceGeometry(), curvas);
            }
        }

        /// <summary>
        ///     Une tramos sueltos en una sola polilinea, mirada en planta: cada tramo se pega por el
        ///     extremo mas cercano, volteandolo si hace falta. Devuelve null si quedan tramos separados
        ///     mas de <paramref name="separacion" /> del resto.
        /// </summary>
        public static List<XYZ> Encadenar(List<Curve> curvas, double separacion)
        {
            var piezas = curvas.Select(Muestrear).Where(p => p.Count >= 2).ToList();
            if (piezas.Count == 0) return null;

            double Planta(XYZ a, XYZ b) => new XYZ(a.X - b.X, a.Y - b.Y, 0).GetLength();

            var cadena = new List<XYZ>(piezas[0]);
            piezas.RemoveAt(0);

            while (piezas.Count > 0)
            {
                //Busca el tramo libre con un extremo mas cerca del inicio o del fin de la cadena
                int mejor = -1;
                bool alFinal = true, voltear = false;
                double distancia = double.MaxValue;
                for (int i = 0; i < piezas.Count; i++)
                {
                    List<XYZ> p = piezas[i];
                    var opciones = new[]
                    {
                        (Planta(cadena[cadena.Count - 1], p[0]), true, false),
                        (Planta(cadena[cadena.Count - 1], p[p.Count - 1]), true, true),
                        (Planta(cadena[0], p[p.Count - 1]), false, false),
                        (Planta(cadena[0], p[0]), false, true)
                    };
                    foreach ((double d, bool fin, bool girar) in opciones)
                    {
                        if (d >= distancia) continue;
                        distancia = d;
                        mejor = i;
                        alFinal = fin;
                        voltear = girar;
                    }
                }

                if (distancia > separacion) return null;

                List<XYZ> pieza = piezas[mejor];
                piezas.RemoveAt(mejor);
                if (voltear) pieza.Reverse();

                if (alFinal) cadena.AddRange(pieza.Skip(1));
                else cadena.InsertRange(0, pieza.Take(pieza.Count - 1));
            }

            return cadena;
        }

        /// <summary>Solidos de un elemento en coordenadas del modelo, incluida la geometria de familias.</summary>
        public static List<Solid> ObtenerSolidos(Element elemento)
        {
            var solidos = new List<Solid>();
            GeometryElement geometria = elemento.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine });
            if (geometria != null) Recolectar(geometria, solidos);
            return solidos;
        }

        private static void Recolectar(GeometryElement geometria, List<Solid> solidos)
        {
            foreach (GeometryObject objeto in geometria)
            {
                if (objeto is Solid solido && solido.Faces.Size > 0 && solido.Volume > 1e-6)
                    solidos.Add(solido);
                else if (objeto is GeometryInstance instancia)
                    Recolectar(instancia.GetInstanceGeometry(), solidos);
            }
        }

        /// <summary>
        ///     Corta los solidos con la superficie vertical que sigue al eje, desplazada
        ///     <paramref name="lateral" />. Devuelve polilineas en el plano desarrollado:
        ///     X = abscisa sobre el eje, Y = cota Z del modelo.
        /// </summary>
        public static List<List<XYZ>> Cortar(IEnumerable<Solid> solidos, EjeDesarrollo eje, double lateral,
            double abscisaMin, double abscisaMax, double tolerancia)
        {
            XYZ Desarrollar(XYZ punto)
            {
                eje.Proyectar(punto, out double abscisa, out double distancia);
                return new XYZ(abscisa, punto.Z, distancia - lateral);
            }

            return CorteSolidos.Cortar(solidos, Desarrollar, p => p.X >= abscisaMin && p.X <= abscisaMax)
                .Select(traza => Simplificar(traza.Puntos, tolerancia))
                .ToList();
        }

        /// <summary>Quita los puntos intermedios que quedan alineados dentro de la tolerancia.</summary>
        public static List<XYZ> Simplificar(List<XYZ> puntos, double tolerancia)
        {
            var resultado = new List<XYZ> { puntos[0] };
            for (int i = 1; i < puntos.Count - 1; i++)
            {
                XYZ a = resultado[resultado.Count - 1];
                XYZ ab = puntos[i + 1] - a;
                double largo = ab.GetLength();
                if (largo < 1e-9) continue;
                if (ab.CrossProduct(puntos[i] - a).GetLength() / largo > tolerancia) resultado.Add(puntos[i]);
            }

            resultado.Add(puntos[puntos.Count - 1]);
            return resultado;
        }

        /// <summary>Milimetros en papel convertidos a pies de modelo segun la escala de la vista.</summary>
        public static double PapelAModelo(double milimetros, int escala) =>
            UnitUtils.ConvertToInternalUnits(milimetros * escala / 1000.0, UnitTypeId.Meters);

        /// <summary>Estilos de linea del proyecto, ordenados por nombre.</summary>
        public static List<GraphicsStyle> EstilosDeLinea(Document doc)
        {
            var estilos = new List<GraphicsStyle>();
            foreach (Category subcategoria in doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines).SubCategories)
            {
                GraphicsStyle estilo = subcategoria.GetGraphicsStyle(GraphicsStyleType.Projection);
                if (estilo != null) estilos.Add(estilo);
            }

            return estilos.OrderBy(e => e.Name).ToList();
        }

        /// <summary>Las vistas 3D y las tablas no admiten lineas de detalle ni textos.</summary>
        public static bool AdmiteDetalle(View vista) =>
            vista != null && !vista.IsTemplate &&
            (vista.ViewType == ViewType.FloorPlan || vista.ViewType == ViewType.CeilingPlan ||
             vista.ViewType == ViewType.EngineeringPlan || vista.ViewType == ViewType.AreaPlan ||
             vista.ViewType == ViewType.Section || vista.ViewType == ViewType.Elevation ||
             vista.ViewType == ViewType.Detail || vista.ViewType == ViewType.DraftingView);
    }
}
