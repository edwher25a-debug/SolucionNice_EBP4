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

        /// <summary>
        ///     Corta un terreno (superficie topografica o toposolido) con la superficie vertical del eje y
        ///     devuelve solo su perfil superior: polilineas en el plano desarrollado, ordenadas por X.
        ///     Cada triangulo cortado aporta un segmento y el perfil es la envolvente de arriba de todos,
        ///     asi una malla con triangulos grandes no queda en pedazos. Se parte en otra polilinea donde
        ///     el terreno deja un hueco de mas de <paramref name="hueco" />.
        /// </summary>
        public static List<List<XYZ>> CortarTerreno(Element terreno, EjeDesarrollo eje, double lateral,
            double abscisaMin, double abscisaMax, double hueco, double tolerancia)
        {
            var segmentos = new List<List<XYZ>>();
            GeometryElement geometria = terreno.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine });
            if (geometria != null) CortarMallas(geometria, eje, lateral, segmentos);

            List<List<XYZ>> dentro = segmentos
                .Where(sg => Math.Max(sg[0].X, sg[1].X) >= abscisaMin && Math.Min(sg[0].X, sg[1].X) <= abscisaMax)
                .ToList();

            var envolvente = new Envolvente(dentro, hueco, Math.Max(hueco, 1.0), unaLinea: true);
            return envolvente.Tramos
                .Select(tramo => tramo.Where(p => p.X >= abscisaMin && p.X <= abscisaMax).Select(p => new XYZ(p.X, p.Arriba, 0)).ToList())
                .Where(perfil => perfil.Count >= 2)
                .Select(perfil => Simplificar(perfil, tolerancia))
                .ToList();
        }

        //Mallas de la superficie topografica y caras de arriba de un toposolido
        private static void CortarMallas(GeometryElement geometria, EjeDesarrollo eje, double lateral, List<List<XYZ>> segmentos)
        {
            foreach (GeometryObject objeto in geometria)
            {
                if (objeto is Mesh malla)
                    CortarMalla(malla, eje, lateral, segmentos);
                else if (objeto is Solid solido)
                {
                    foreach (Face cara in solido.Faces)
                    {
                        Mesh? caraMalla = cara.Triangulate();
                        if (caraMalla != null) CortarMalla(caraMalla, eje, lateral, segmentos);
                    }
                }
                else if (objeto is GeometryInstance instancia)
                    CortarMallas(instancia.GetInstanceGeometry(), eje, lateral, segmentos);
            }
        }

        //Un segmento por cada triangulo que cruza la superficie de corte. Los lados y el fondo de un
        //toposolido tambien se cortan, pero quedan por debajo y la envolvente de arriba los descarta
        private static void CortarMalla(Mesh malla, EjeDesarrollo eje, double lateral, List<List<XYZ>> segmentos)
        {
            //X = abscisa, Y = cota, Z = distancia con signo a la superficie de corte
            var vertices = new List<XYZ>(malla.Vertices.Count);
            foreach (XYZ v in malla.Vertices)
            {
                eje.Proyectar(v, out double abscisa, out double distancia);
                vertices.Add(new XYZ(abscisa, v.Z, distancia - lateral));
            }

            for (int t = 0; t < malla.NumTriangles; t++)
            {
                MeshTriangle triangulo = malla.get_Triangle(t);
                var cruces = new List<XYZ>(2);
                for (int k = 0; k < 3 && cruces.Count < 2; k++)
                {
                    XYZ a = vertices[(int)triangulo.get_Index(k)];
                    XYZ b = vertices[(int)triangulo.get_Index((k + 1) % 3)];
                    if (a.Z * b.Z > 0 || Math.Abs(a.Z - b.Z) < 1e-12) continue;
                    double f = a.Z / (a.Z - b.Z);
                    var cruce = new XYZ(a.X + (b.X - a.X) * f, a.Y + (b.Y - a.Y) * f, 0);

                    //Un vertice sobre la superficie de corte da el mismo cruce en sus dos lados
                    if (cruces.Count == 0 || cruce.DistanceTo(cruces[0]) > 1e-6) cruces.Add(cruce);
                }

                if (cruces.Count == 2) segmentos.Add(cruces);
            }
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

    /// <summary>
    ///     Silueta de un conjunto de polilineas del plano desarrollado: en cada X, la Y mas alta y la
    ///     mas baja. Sirve para dibujar el tablero como una sola region aunque por dentro tenga celdas,
    ///     juntas o piezas separadas.
    /// </summary>
    public sealed class Envolvente
    {
        /// <summary>Tramos continuos: cada uno con sus puntos (x, arriba, abajo) ordenados por x.</summary>
        public List<List<(double X, double Arriba, double Abajo)>> Tramos { get; } = new List<List<(double X, double Arriba, double Abajo)>>();

        /// <param name="unaLinea">
        ///     true para una superficie (terreno): basta una linea en x. false para un solido (tablero):
        ///     hacen falta arriba y abajo distintos, asi los bordes sueltos no forman region.
        /// </param>
        public Envolvente(IEnumerable<List<XYZ>> polilineas, double hueco, double paso, bool unaLinea = false)
        {
            var segmentos = new List<(XYZ A, XYZ B)>();
            foreach (List<XYZ> polilinea in polilineas)
                for (int i = 0; i + 1 < polilinea.Count; i++)
                    segmentos.Add(polilinea[i].X <= polilinea[i + 1].X ? (polilinea[i], polilinea[i + 1]) : (polilinea[i + 1], polilinea[i]));
            if (segmentos.Count == 0) return;

            //Intervalos de X cubiertos, uniendo los que se tocan o quedan a menos de un hueco
            var intervalos = new List<(double Desde, double Hasta)>();
            foreach ((XYZ a, XYZ b) in segmentos.OrderBy(s => s.A.X))
            {
                if (intervalos.Count > 0 && a.X <= intervalos[intervalos.Count - 1].Hasta + hueco)
                    intervalos[intervalos.Count - 1] = (intervalos[intervalos.Count - 1].Desde, Math.Max(intervalos[intervalos.Count - 1].Hasta, b.X));
                else
                    intervalos.Add((a.X, b.X));
            }

            //Cubetas por X para no recorrer todos los segmentos en cada muestra
            double origen = segmentos.Min(sg => sg.A.X);
            double ancho = Math.Max(4 * paso, 1e-3);
            var cubetas = new Dictionary<int, List<(XYZ A, XYZ B)>>();
            foreach ((XYZ a, XYZ b) in segmentos)
            {
                for (int k = (int)Math.Floor((a.X - origen) / ancho); k <= (int)Math.Floor((b.X - origen) / ancho); k++)
                {
                    if (!cubetas.TryGetValue(k, out List<(XYZ A, XYZ B)>? lista)) cubetas[k] = lista = new List<(XYZ A, XYZ B)>();
                    lista.Add((a, b));
                }
            }

            const double casi = 1e-4;
            foreach ((double desde, double hasta) in intervalos)
            {
                if (hasta - desde < 10 * casi) continue;

                //Muestras: a cada lado de cada vertice (para no perder escalones) y cada paso
                var xs = new List<double>();
                foreach (double x in segmentos.SelectMany(sg => new[] { sg.A.X, sg.B.X }).Where(x => x >= desde && x <= hasta))
                {
                    xs.Add(x - casi);
                    xs.Add(x + casi);
                }
                for (double x = desde; x < hasta; x += paso) xs.Add(x);
                xs.Add(desde + casi);
                xs.Add(hasta - casi);

                var tramo = new List<(double X, double Arriba, double Abajo)>();
                foreach (double x in xs.Where(x => x > desde && x < hasta).OrderBy(x => x))
                {
                    if (tramo.Count > 0 && x - tramo[tramo.Count - 1].X < casi / 2) continue;

                    double arriba = double.MinValue, abajo = double.MaxValue;
                    if (!cubetas.TryGetValue((int)Math.Floor((x - origen) / ancho), out List<(XYZ A, XYZ B)>? cercanos)) continue;
                    foreach ((XYZ a, XYZ b) in cercanos)
                    {
                        if (x < a.X || x > b.X) continue;
                        if (b.X - a.X < 1e-9)
                        {
                            arriba = Math.Max(arriba, Math.Max(a.Y, b.Y));
                            abajo = Math.Min(abajo, Math.Min(a.Y, b.Y));
                            continue;
                        }

                        double y = a.Y + (b.Y - a.Y) * (x - a.X) / (b.X - a.X);
                        arriba = Math.Max(arriba, y);
                        abajo = Math.Min(abajo, y);
                    }

                    if (arriba > abajo || (unaLinea && arriba == abajo)) tramo.Add((x, arriba, abajo));
                }

                if (tramo.Count >= 2) Tramos.Add(tramo);
            }
        }

        /// <summary>Cota de arriba y de abajo en x, o false si en x no hay tablero.</summary>
        public bool En(double x, out double arriba, out double abajo)
        {
            arriba = abajo = 0;
            foreach (List<(double X, double Arriba, double Abajo)> tramo in Tramos)
            {
                if (x < tramo[0].X || x > tramo[tramo.Count - 1].X) continue;
                int i = tramo.FindIndex(p => p.X >= x);
                if (i <= 0)
                {
                    arriba = tramo[0].Arriba;
                    abajo = tramo[0].Abajo;
                    return true;
                }

                var antes = tramo[i - 1];
                var despues = tramo[i];
                double f = (x - antes.X) / (despues.X - antes.X);
                arriba = antes.Arriba + (despues.Arriba - antes.Arriba) * f;
                abajo = antes.Abajo + (despues.Abajo - antes.Abajo) * f;
                return true;
            }

            return false;
        }

        /// <summary>Contorno cerrado de cada tramo: arriba de izquierda a derecha y abajo de vuelta.</summary>
        public List<List<XYZ>> Contornos(double tolerancia)
        {
            var contornos = new List<List<XYZ>>();
            foreach (List<(double X, double Arriba, double Abajo)> tramo in Tramos)
            {
                List<XYZ> arriba = MetodoDesarrollo.Simplificar(tramo.Select(p => new XYZ(p.X, p.Arriba, 0)).ToList(), tolerancia);
                List<XYZ> abajo = MetodoDesarrollo.Simplificar(tramo.Select(p => new XYZ(p.X, p.Abajo, 0)).ToList(), tolerancia);
                abajo.Reverse();
                contornos.Add(arriba.Concat(abajo).ToList());
            }

            return contornos;
        }
    }
}
