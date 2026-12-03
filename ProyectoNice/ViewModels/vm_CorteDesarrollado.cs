using System.Globalization;
using System.Text.RegularExpressions;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using ProyectoNice.Utils;

namespace ProyectoNice.ViewModels
{
    /// <summary>
    ///     Alzado desarrollado de un puente a lo largo de una linea guia (recta o curva), en una vista de dibujo:
    ///     X = longitud medida sobre la guia, Y = cota del modelo.
    ///     Dibuja el tablero como una region gris, el corte de pilas y estribos, el perfil del terreno,
    ///     los ejes de apoyo con su PK (parametros PED_Nombre y PED_PK), las cotas de vanos y canto,
    ///     y una grilla de niveles y PK.
    ///     Revit no tiene secciones curvas, asi que el resultado es un dibujo y no se actualiza si cambia el modelo.
    /// </summary>
    public sealed class vm_CorteDesarrollado : vm_Herramienta
    {
        private const string EstiloPorDefecto = "(por defecto)";
        private const string SinRelleno = "(sin relleno)";
        private const string ParametroNombre = "PED_Nombre";
        private const string ParametroPk = "PED_PK";

        //Datos de entrada
        public Document doc;
        public Selection seleccion;

        //Vista de salida
        public string NombreTB { get; set; } = "Corte desarrollado";
        public int EscalaTB { get; set; }
        public bool InvertirCK { get; set; }

        //Superficie de corte, en metros
        public double ProlongarInicioTB { get; set; }
        public double ProlongarFinTB { get; set; }
        public double DesfaseTB { get; set; }

        //Segundo corte de pilas y estribos, paralelo, para lo que se ve mas alla del corte
        public bool SegundoCorteCK { get; set; }
        public double DesfaseSegundoTB { get; set; } = 0.35;

        //Anotaciones
        public bool AcotarCK { get; set; } = true;
        public bool NivelesCK { get; set; } = true;
        public double IntervaloNivelTB { get; set; } = 10;
        public double IntervaloPkTB { get; set; } = 50;

        //Estilos de linea
        private readonly List<GraphicsStyle> estilos;
        public List<string> ListaEstilosCB { get; }
        public string EstiloCorteSeleccCB { get; set; }
        public string EstiloVistoSeleccCB { get; set; }
        public string EstiloEjeSeleccCB { get; set; }
        public string EstiloTerrenoSeleccCB { get; set; }
        public string EstiloGrillaSeleccCB { get; set; }

        //Tipos
        private readonly List<FilledRegionType> rellenos;
        public List<string> ListaRellenosCB { get; }
        public string RellenoSeleccCB { get; set; }
        public List<string> ListaRellenosTerrenoCB { get; }
        public string RellenoTerrenoSeleccCB { get; set; }
        public double EspesorTerrenoTB { get; set; } = 3;

        private readonly List<DimensionType> tiposCota;
        public List<string> ListaCotasCB { get; }
        public string CotaSeleccCB { get; set; }

        private readonly List<TextNoteType> tiposTexto;
        public List<string> ListaTextosCB { get; }
        public string TextoSeleccCB { get; set; }

        //Botones
        public RelayCommand AceptarBT { get; set; }

        //Constructor
        public vm_CorteDesarrollado(Document doc, Selection seleccion)
        {
            this.doc = doc;
            this.seleccion = seleccion;

            EscalaTB = Math.Max(1, doc.ActiveView?.Scale ?? 50);

            estilos = MetodoDesarrollo.EstilosDeLinea(doc);
            ListaEstilosCB = new List<string> { EstiloPorDefecto };
            ListaEstilosCB.AddRange(estilos.Select(e => e.Name));
            EstiloCorteSeleccCB = EstiloPorDefecto;
            EstiloVistoSeleccCB = EstiloPorDefecto;
            EstiloEjeSeleccCB = BuscarNombre(ListaEstilosCB, "eje estructural", "eje") ?? EstiloPorDefecto;
            EstiloTerrenoSeleccCB = BuscarNombre(ListaEstilosCB, "terreno", "topo") ?? EstiloPorDefecto;
            EstiloGrillaSeleccCB = EstiloPorDefecto;

            rellenos = new FilteredElementCollector(doc).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>()
                .OrderBy(t => t.Name).ToList();
            ListaRellenosCB = rellenos.Select(t => t.Name).ToList();
            RellenoSeleccCB = BuscarNombre(ListaRellenosCB, "gris", "gray", "grey") ?? ListaRellenosCB.FirstOrDefault() ?? "";
            ListaRellenosTerrenoCB = new List<string> { SinRelleno };
            ListaRellenosTerrenoCB.AddRange(ListaRellenosCB);
            RellenoTerrenoSeleccCB = BuscarNombre(ListaRellenosCB, "tierra", "terreno", "earth", "suelo") ?? SinRelleno;

            tiposCota = new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>()
                .Where(t => t.StyleType == DimensionStyleType.Linear && !string.IsNullOrEmpty(t.Name))
                .OrderBy(t => t.Name).ToList();
            ListaCotasCB = tiposCota.Select(t => t.Name).ToList();
            ElementId cotaPorDefecto = doc.GetDefaultElementTypeId(ElementTypeGroup.LinearDimensionType);
            CotaSeleccCB = tiposCota.FirstOrDefault(t => t.Id == cotaPorDefecto)?.Name ?? ListaCotasCB.FirstOrDefault() ?? "";

            tiposTexto = new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>()
                .OrderBy(t => t.Name).ToList();
            ListaTextosCB = tiposTexto.Select(t => t.Name).ToList();
            ElementId textoPorDefecto = doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
            TextoSeleccCB = tiposTexto.FirstOrDefault(t => t.Id == textoPorDefecto)?.Name ?? ListaTextosCB.FirstOrDefault() ?? "";

            AceptarBT = new RelayCommand(Validar);
        }

        private static string BuscarNombre(List<string> nombres, params string[] claves)
        {
            foreach (string clave in claves)
            {
                string encontrado = nombres.FirstOrDefault(n => n.IndexOf(clave, StringComparison.OrdinalIgnoreCase) >= 0);
                if (encontrado != null) return encontrado;
            }

            return null;
        }

        public void Validar()
        {
            if (string.IsNullOrWhiteSpace(NombreTB) || EscalaTB < 1 || ProlongarInicioTB < 0 || ProlongarFinTB < 0)
            {
                Aviso("Corte desarrollado: revise el nombre, la escala y las prolongaciones.");
                return;
            }

            if (NivelesCK && (IntervaloNivelTB <= 0 || IntervaloPkTB <= 0))
            {
                Aviso("Corte desarrollado: los intervalos de la grilla deben ser mayores que cero.");
                return;
            }

            Ejecutar(Aceptar);
        }

        public void Aceptar()
        {
            //01_Seleccion en cuatro pasos: guia, tablero, pilas y estribos, topografia
            List<Element> guias;
            List<Element> tablero;
            List<Element> apoyos;
            Element terreno;
            try
            {
                List<Element> previos = seleccion.GetElementIds().Select(id => doc.GetElement(id)).Where(e => e != null).ToList();
                List<Element> lineasPrevias = previos.Where(e => e is CurveElement || e is Grid || e is MultiSegmentGrid).ToList();

                guias = lineasPrevias.Count > 0
                    ? lineasPrevias
                    : Elegir(new FiltroGuia(), "1/4 Seleccione la linea o eje guia (uno o varios tramos) y pulse Finalizar");

                var usados = new HashSet<ElementId>(guias.Select(g => g.Id));
                tablero = Elegir(new FiltroCortable(), "2/4 Seleccione el TABLERO y pulse Finalizar")
                    .Where(e => usados.Add(e.Id)).ToList();
                apoyos = Elegir(new FiltroCortable(), "3/4 Seleccione las PILAS y ESTRIBOS con su cimentacion y pulse Finalizar")
                    .Where(e => usados.Add(e.Id)).ToList();
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                Aviso("Corte desarrollado: cancelado.");
                return;
            }

            try
            {
                Reference referencia = seleccion.PickObject(ObjectType.Element, new FiltroTopografia(), "4/4 Seleccione la topografia (Esc para omitir)");
                terreno = doc.GetElement(referencia);
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                terreno = null;
            }

            if (guias.Count == 0 || tablero.Count + apoyos.Count == 0)
            {
                Aviso("Corte desarrollado: hace falta una linea o eje guia y el tablero o las pilas.");
                return;
            }

            //02_Eje de desarrollo: los tramos se unen en una sola linea, por defecto de izquierda a derecha de la vista activa
            List<Element> sinLineas = guias.Where(g => MetodoDesarrollo.CurvasGuia(g).Count == 0).ToList();
            if (sinLineas.Count > 0)
            {
                Aviso($"Corte desarrollado: \"{sinLineas[0].Name}\" no tiene lineas que sirvan de guia.");
                return;
            }

            List<XYZ> polilinea = MetodoDesarrollo.Encadenar(guias.SelectMany(MetodoDesarrollo.CurvasGuia).ToList(), Pies(0.05));
            if (polilinea == null)
            {
                Aviso("Corte desarrollado: los tramos de la guia no forman una sola linea continua (hay huecos de mas de 5 cm).");
                return;
            }

            XYZ derecha = doc.ActiveView?.RightDirection ?? XYZ.BasisX;
            bool alReves = (polilinea[polilinea.Count - 1] - polilinea[0]).DotProduct(derecha) < 0;
            if (alReves != InvertirCK) polilinea.Reverse();

            var eje = new EjeDesarrollo(polilinea);
            if (eje.Longitud < doc.Application.ShortCurveTolerance)
            {
                Aviso("Corte desarrollado: la linea guia es vertical o demasiado corta.");
                return;
            }

            double abscisaMin = -Pies(ProlongarInicioTB);
            double abscisaMax = eje.Longitud + Pies(ProlongarFinTB);
            double tolerancia = Pies(0.0005);

            //03_Cortes. Las familias anidadas compartidas son elementos aparte: se suman sus solidos
            List<Element> tableroTodo = tablero.SelectMany(ConAnidadas).ToList();
            List<Element> apoyosTodo = apoyos.SelectMany(ConAnidadas).ToList();

            List<List<XYZ>> corteTablero = MetodoDesarrollo.Cortar(tableroTodo.SelectMany(MetodoDesarrollo.ObtenerSolidos),
                eje, Pies(DesfaseTB), abscisaMin, abscisaMax, tolerancia);
            var envolvente = new Envolvente(corteTablero, Pies(0.05), Pies(0.5));

            List<Solid> solidosApoyos = apoyosTodo.SelectMany(MetodoDesarrollo.ObtenerSolidos).ToList();
            List<List<XYZ>> corteApoyos = MetodoDesarrollo.Cortar(solidosApoyos, eje, Pies(DesfaseTB), abscisaMin, abscisaMax, tolerancia);
            List<List<XYZ>> vistoApoyos = SegundoCorteCK
                ? MetodoDesarrollo.Cortar(solidosApoyos, eje, Pies(DesfaseTB + DesfaseSegundoTB), abscisaMin, abscisaMax, tolerancia)
                : new List<List<XYZ>>();

            List<List<XYZ>> perfilTerreno = terreno != null
                ? MetodoDesarrollo.CortarTerreno(terreno, eje, Pies(DesfaseTB), abscisaMin, abscisaMax, Pies(2), Pies(0.01))
                : new List<List<XYZ>>();

            if (corteTablero.Count == 0 && corteApoyos.Count == 0)
            {
                Aviso("Corte desarrollado: la linea guia no atraviesa ni el tablero ni las pilas elegidas.");
                return;
            }

            //04_Ejes de apoyo desde PED_Nombre y PED_PK
            List<EjeApoyo> ejes = EjesDeApoyo(apoyos, eje, out int sinPk);

            //05_Extension del dibujo
            List<XYZ> puntos = corteTablero.Concat(corteApoyos).Concat(vistoApoyos).Concat(perfilTerreno).SelectMany(p => p).ToList();
            double xMin = Math.Min(puntos.Min(p => p.X), ejes.Count > 0 ? ejes.Min(e => e.X) : double.MaxValue);
            double xMax = Math.Max(puntos.Max(p => p.X), ejes.Count > 0 ? ejes.Max(e => e.X) : double.MinValue);
            double yMin = puntos.Min(p => p.Y);
            double yMax = puntos.Max(p => p.Y);

            //06_Vista de dibujo
            ViewDrafting vista;
            var resumen = new List<string>();
            var avisos = new List<string>();
            using (Transaction transaccion = new Transaction(doc, "Corte desarrollado"))
            {
                transaccion.Start();

                ViewFamilyType tipoVista = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
                    .First(t => t.ViewFamily == ViewFamily.Drafting);
                vista = ViewDrafting.Create(doc, tipoVista.Id);
                vista.Name = NombreLibre(NombreTB.Trim());
                vista.Scale = EscalaTB;

                var dibujo = new Dibujo(doc, vista, tiposTexto.FirstOrDefault(t => t.Name == TextoSeleccCB));
                double fondo = yMin - dibujo.Mm(5);

                //Grilla de niveles y PK, al fondo
                Pk pk = Pk.Desde(ejes);
                if (NivelesCK)
                {
                    fondo = Grilla(dibujo, xMin, xMax, yMin, yMax, pk, avisos);
                    if (pk == null) avisos.Add($"sin {ParametroPk} en los ejes no se dibujan las lineas de PK");
                }

                //Tablero: una sola region gris con el contorno exterior
                int regiones = Tablero(dibujo, envolvente, avisos);
                if (regiones > 0) resumen.Add($"{regiones} region(es) de tablero");

                //Relleno del terreno antes que las lineas, para que no las tape
                int rellenosTerreno = RellenoTerreno(dibujo, perfilTerreno, avisos);
                if (rellenosTerreno > 0) resumen.Add($"{rellenosTerreno} relleno(s) de terreno");

                //Pilas, estribos y terreno
                var dibujadas = new HashSet<string>();
                int lineas = dibujo.Polilineas(corteApoyos, Estilo(EstiloCorteSeleccCB), dibujadas)
                             + dibujo.Polilineas(vistoApoyos, Estilo(EstiloVistoSeleccCB), dibujadas);
                if (lineas > 0) resumen.Add($"{lineas} lineas de pilas y estribos");
                int lineasTerreno = dibujo.Polilineas(perfilTerreno, Estilo(EstiloTerrenoSeleccCB), dibujadas);
                if (terreno != null)
                {
                    if (lineasTerreno > 0) resumen.Add($"{lineasTerreno} lineas de terreno");
                    else avisos.Add("la guia no cruza la topografia");
                }

                //Ejes de apoyo con su nombre y PK
                double techo = yMax + dibujo.Mm(24);
                foreach (EjeApoyo apoyo in ejes)
                {
                    apoyo.Linea = dibujo.Linea(new XYZ(apoyo.X, fondo, 0), new XYZ(apoyo.X, techo, 0), Estilo(EstiloEjeSeleccCB));
                    dibujo.Texto(new XYZ(apoyo.X, techo + dibujo.Mm(1), 0), $"EJE {apoyo.Nombre}\nPK {apoyo.PkTexto}",
                        HorizontalTextAlignment.Left, VerticalTextAlignment.Middle, Math.PI / 2);
                }

                if (ejes.Count > 0) resumen.Add($"{ejes.Count} ejes de apoyo");

                //Cotas: vanos entre ejes, total y canto del tablero en cada eje
                if (AcotarCK)
                {
                    int cotas = Cotas(dibujo, ejes, envolvente, yMax, avisos);
                    if (cotas > 0) resumen.Add($"{cotas} cotas");
                }

                //Cota de nivel donde cada eje toca la parte de arriba del tablero
                if (NivelesCK)
                {
                    int niveles = 0;
                    foreach (EjeApoyo apoyo in ejes)
                    {
                        if (!envolvente.En(apoyo.X, out double arriba, out _)) continue;
                        CotaNivel(dibujo, apoyo.X, arriba);
                        niveles++;
                    }

                    if (niveles > 0) resumen.Add($"{niveles} cotas de nivel");
                }

                transaccion.Commit();
            }

            new UIDocument(doc).ActiveView = vista;

            if (sinPk > 0) avisos.Add($"{sinPk} pila(s) o estribo(s) sin {ParametroPk}, sin eje");
            Aviso($"Corte desarrollado: vista \"{vista.Name}\" con {string.Join(", ", resumen)}. " +
                  $"Longitud de la guia: {Metros(eje.Longitud):F2} m." +
                  (avisos.Count > 0 ? $" Ojo: {string.Join("; ", avisos)}." : ""));
        }

        private List<Element> Elegir(ISelectionFilter filtro, string mensaje) =>
            seleccion.PickObjects(ObjectType.Element, filtro, mensaje).Select(r => doc.GetElement(r)).Where(e => e != null).ToList();

        //El elemento y, si es una familia, sus familias anidadas compartidas, a cualquier profundidad
        private IEnumerable<Element> ConAnidadas(Element elemento)
        {
            yield return elemento;
            if (!(elemento is FamilyInstance instancia)) yield break;
            foreach (ElementId id in instancia.GetSubComponentIds())
            {
                Element anidada = doc.GetElement(id);
                if (anidada == null) continue;
                foreach (Element hija in ConAnidadas(anidada)) yield return hija;
            }
        }

        private GraphicsStyle Estilo(string nombre) => estilos.FirstOrDefault(e => e.Name == nombre);

        private static double Pies(double metros) => UnitUtils.ConvertToInternalUnits(metros, UnitTypeId.Meters);
        private static double Metros(double pies) => UnitUtils.ConvertFromInternalUnits(pies, UnitTypeId.Meters);

        private string NombreLibre(string nombre)
        {
            var usados = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Select(v => v.Name));
            string libre = nombre;
            for (int i = 2; usados.Contains(libre); i++) libre = $"{nombre} {i}";
            return libre;
        }

        #region Ejes de apoyo

        private sealed class EjeApoyo
        {
            public string Nombre = "";
            public string PkTexto = "";
            public double? PkMetros;
            public double X;
            public DetailCurve Linea;
        }

        //Un eje por cada PED_Nombre, en el centro de los elementos que lo llevan, proyectado sobre la guia.
        //El parametro se busca en el elemento y en las familias que lo contienen (familias anidadas)
        private List<EjeApoyo> EjesDeApoyo(List<Element> apoyos, EjeDesarrollo eje, out int sinPk)
        {
            var cajas = new Dictionary<string, (EjeApoyo Eje, XYZ Min, XYZ Max)>();
            sinPk = 0;

            foreach (Element apoyo in apoyos)
            {
                bool conPk = false;
                foreach (Element parte in ConAnidadas(apoyo))
                {
                    Element portador = Portador(parte);
                    if (portador == null) continue;
                    conPk = true;

                    BoundingBoxXYZ caja = parte.get_BoundingBox(null);
                    if (caja == null) continue;

                    string pkTexto = Texto(portador, ParametroPk);
                    string nombre = Texto(portador, ParametroNombre);
                    string clave = string.IsNullOrEmpty(nombre) ? pkTexto : nombre;

                    if (cajas.TryGetValue(clave, out var existente))
                    {
                        cajas[clave] = (existente.Eje,
                            new XYZ(Math.Min(existente.Min.X, caja.Min.X), Math.Min(existente.Min.Y, caja.Min.Y), Math.Min(existente.Min.Z, caja.Min.Z)),
                            new XYZ(Math.Max(existente.Max.X, caja.Max.X), Math.Max(existente.Max.Y, caja.Max.Y), Math.Max(existente.Max.Z, caja.Max.Z)));
                    }
                    else
                    {
                        var nuevo = new EjeApoyo { Nombre = clave, PkTexto = pkTexto, PkMetros = Pk.Leer(pkTexto) };
                        cajas[clave] = (nuevo, caja.Min, caja.Max);
                    }
                }

                if (!conPk) sinPk++;
            }

            var ejes = new List<EjeApoyo>();
            foreach (var (ejeApoyo, min, max) in cajas.Values)
            {
                eje.Proyectar((min + max) / 2, out double abscisa, out _);
                ejeApoyo.X = abscisa;
                ejes.Add(ejeApoyo);
            }

            return ejes.OrderBy(e => e.X).ToList();
        }

        //El propio elemento o la primera familia que lo contiene con PED_PK lleno
        private static Element Portador(Element elemento)
        {
            Element actual = elemento;
            for (int nivel = 0; actual != null && nivel < 20; nivel++)
            {
                if (!string.IsNullOrWhiteSpace(Texto(actual, ParametroPk))) return actual;
                actual = (actual as FamilyInstance)?.SuperComponent;
            }

            return null;
        }

        private static string Texto(Element elemento, string parametro)
        {
            Parameter p = elemento.LookupParameter(parametro);
            if (p == null || !p.HasValue) return "";
            string valor = p.StorageType == StorageType.String ? p.AsString() : p.AsValueString();
            return valor?.Trim() ?? "";
        }

        //PK a lo largo del dibujo: PK = origen + signo * abscisa, ajustado a los PED_PK de los ejes
        private sealed class Pk
        {
            private double origen;
            private double signo;

            public static double? Leer(string texto)
            {
                if (string.IsNullOrWhiteSpace(texto)) return null;
                Match m = Regex.Match(texto, @"(\d+)\s*\+\s*(\d+(?:[.,]\d+)?)");
                if (m.Success)
                    return double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 1000 +
                           double.Parse(m.Groups[2].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
                return double.TryParse(texto.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double metros)
                    ? metros
                    : (double?)null;
            }

            public static Pk Desde(List<EjeApoyo> ejes)
            {
                List<EjeApoyo> conPk = ejes.Where(e => e.PkMetros.HasValue).OrderBy(e => e.X).ToList();
                if (conPk.Count == 0) return null;

                double signo = 1;
                if (conPk.Count >= 2 && conPk[conPk.Count - 1].PkMetros.Value < conPk[0].PkMetros.Value) signo = -1;

                List<double> origenes = conPk.Select(e => e.PkMetros.Value - signo * Metros(e.X)).OrderBy(o => o).ToList();
                return new Pk { signo = signo, origen = origenes[origenes.Count / 2] };
            }

            public double En(double x) => origen + signo * Metros(x);
            public double X(double pk) => Pies((pk - origen) * signo);

            public static string Formato(double metros)
            {
                metros = Math.Round(metros, 3);
                string signoTexto = metros < 0 ? "-" : "";
                metros = Math.Abs(metros);
                double km = Math.Floor(metros / 1000);
                double resto = Math.Round(metros - km * 1000, 3);
                return $"PK {signoTexto}{km.ToString("00", CultureInfo.InvariantCulture)}+{resto.ToString("000.000", CultureInfo.InvariantCulture)}";
            }
        }

        #endregion

        #region Dibujo

        //Lineas, textos y conversiones de la vista de dibujo
        private sealed class Dibujo
        {
            private readonly Document doc;
            private readonly TextNoteType tipoTexto;
            public readonly ViewDrafting Vista;
            public readonly double Corta;

            public Dibujo(Document doc, ViewDrafting vista, TextNoteType tipoTexto)
            {
                this.doc = doc;
                this.tipoTexto = tipoTexto;
                Vista = vista;
                Corta = doc.Application.ShortCurveTolerance;
            }

            public double Mm(double milimetros) => MetodoDesarrollo.PapelAModelo(milimetros, Vista.Scale);

            public DetailCurve Linea(XYZ a, XYZ b, GraphicsStyle estilo)
            {
                if (a.DistanceTo(b) < Corta) return null;
                DetailCurve detalle = doc.Create.NewDetailCurve(Vista, Line.CreateBound(a, b));
                if (estilo != null) detalle.LineStyle = estilo;
                return detalle;
            }

            //Dibuja las polilineas sin repetir tramos
            public int Polilineas(List<List<XYZ>> polilineas, GraphicsStyle estilo, HashSet<string> dibujadas)
            {
                int cuenta = 0;
                foreach (List<XYZ> polilinea in polilineas)
                {
                    for (int i = 0; i + 1 < polilinea.Count; i++)
                    {
                        var a = new XYZ(polilinea[i].X, polilinea[i].Y, 0);
                        var b = new XYZ(polilinea[i + 1].X, polilinea[i + 1].Y, 0);
                        if (a.DistanceTo(b) < Corta) continue;

                        string claveA = $"{Math.Round(a.X * 300)},{Math.Round(a.Y * 300)}";
                        string claveB = $"{Math.Round(b.X * 300)},{Math.Round(b.Y * 300)}";
                        string clave = string.CompareOrdinal(claveA, claveB) < 0 ? $"{claveA}|{claveB}" : $"{claveB}|{claveA}";
                        if (!dibujadas.Add(clave)) continue;

                        Linea(a, b, estilo);
                        cuenta++;
                    }
                }

                return cuenta;
            }

            public void Texto(XYZ posicion, string texto, HorizontalTextAlignment horizontal, VerticalTextAlignment vertical, double giro = 0)
            {
                ElementId tipo = tipoTexto?.Id ?? doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
                var opciones = new TextNoteOptions(tipo)
                {
                    HorizontalAlignment = horizontal,
                    VerticalAlignment = vertical,
                    Rotation = giro
                };
                TextNote.Create(doc, Vista.Id, posicion, texto, opciones);
            }
        }

        //Region gris del tablero (solo el contorno exterior). Si no hay tipo de region, se dibuja el contorno con lineas
        private int Tablero(Dibujo dibujo, Envolvente envolvente, List<string> avisos)
        {
            FilledRegionType tipo = rellenos.FirstOrDefault(t => t.Name == RellenoSeleccCB);
            int cuenta = 0;

            foreach (List<XYZ> contorno in envolvente.Contornos(Pies(0.002)))
            {
                var puntos = new List<XYZ>();
                foreach (XYZ p in contorno.Select(p => new XYZ(p.X, p.Y, 0)))
                    if (puntos.Count == 0 || p.DistanceTo(puntos[puntos.Count - 1]) > 2 * dibujo.Corta) puntos.Add(p);
                while (puntos.Count > 2 && puntos[0].DistanceTo(puntos[puntos.Count - 1]) <= 2 * dibujo.Corta) puntos.RemoveAt(puntos.Count - 1);
                if (puntos.Count < 3) continue;

                bool hecho = false;
                if (tipo != null)
                {
                    try
                    {
                        var lazo = new CurveLoop();
                        for (int i = 0; i < puntos.Count; i++) lazo.Append(Line.CreateBound(puntos[i], puntos[(i + 1) % puntos.Count]));
                        FilledRegion.Create(doc, tipo.Id, dibujo.Vista.Id, new List<CurveLoop> { lazo });
                        hecho = true;
                    }
                    catch (Exception)
                    {
                        avisos.Add("un tramo del tablero no formo region y se dibujo con lineas");
                    }
                }

                if (!hecho)
                    for (int i = 0; i < puntos.Count; i++)
                        dibujo.Linea(puntos[i], puntos[(i + 1) % puntos.Count], Estilo(EstiloCorteSeleccCB));
                cuenta++;
            }

            return cuenta;
        }

        //Franja rellena bajo el perfil del terreno, de espesor constante en papel
        private int RellenoTerreno(Dibujo dibujo, List<List<XYZ>> perfiles, List<string> avisos)
        {
            FilledRegionType tipo = rellenos.FirstOrDefault(t => t.Name == RellenoTerrenoSeleccCB);
            if (tipo == null || EspesorTerrenoTB <= 0) return 0;

            double espesor = dibujo.Mm(EspesorTerrenoTB);
            int cuenta = 0;
            foreach (List<XYZ> perfil in perfiles)
            {
                //El perfil avanza en X: la franja es el perfil y su copia bajada, sin cruces
                var arriba = new List<XYZ>();
                foreach (XYZ p in perfil)
                    if (arriba.Count == 0 || (p.X > arriba[arriba.Count - 1].X && p.DistanceTo(arriba[arriba.Count - 1]) > 2 * dibujo.Corta))
                        arriba.Add(new XYZ(p.X, p.Y, 0));
                if (arriba.Count < 2) continue;

                List<XYZ> puntos = arriba.Concat(arriba.AsEnumerable().Reverse().Select(p => new XYZ(p.X, p.Y - espesor, 0))).ToList();
                try
                {
                    var lazo = new CurveLoop();
                    for (int i = 0; i < puntos.Count; i++) lazo.Append(Line.CreateBound(puntos[i], puntos[(i + 1) % puntos.Count]));
                    FilledRegion.Create(doc, tipo.Id, dibujo.Vista.Id, new List<CurveLoop> { lazo });
                    cuenta++;
                }
                catch (Exception)
                {
                    avisos.Add("un tramo del terreno no formo relleno");
                }
            }

            return cuenta;
        }

        //Arriba: cadena de vanos entre ejes con VANO 1, VANO 2... y la longitud total. En cada eje: canto del tablero
        private int Cotas(Dibujo dibujo, List<EjeApoyo> ejes, Envolvente envolvente, double yMax, List<string> avisos)
        {
            DimensionType tipo = tiposCota.FirstOrDefault(t => t.Name == CotaSeleccCB);
            List<EjeApoyo> conLinea = ejes.Where(e => e.Linea != null).ToList();
            int cuenta = 0;

            Dimension Crear(Line linea, ReferenceArray referencias) =>
                tipo != null ? doc.Create.NewDimension(dibujo.Vista, linea, referencias, tipo) : doc.Create.NewDimension(dibujo.Vista, linea, referencias);

            try
            {
                if (conLinea.Count >= 2)
                {
                    double x0 = conLinea[0].X;
                    double x1 = conLinea[conLinea.Count - 1].X;

                    var cadena = new ReferenceArray();
                    foreach (EjeApoyo e in conLinea) cadena.Append(e.Linea.GeometryCurve.Reference);
                    double fila1 = yMax + dibujo.Mm(10);
                    Dimension vanos = Crear(Line.CreateBound(new XYZ(x0, fila1, 0), new XYZ(x1, fila1, 0)), cadena);
                    if (vanos.NumberOfSegments > 1)
                        for (int i = 0; i < vanos.NumberOfSegments; i++) vanos.Segments.get_Item(i).Below = $"VANO {i + 1}";
                    else
                        vanos.Below = "VANO 1";
                    cuenta++;

                    if (conLinea.Count > 2)
                    {
                        var total = new ReferenceArray();
                        total.Append(conLinea[0].Linea.GeometryCurve.Reference);
                        total.Append(conLinea[conLinea.Count - 1].Linea.GeometryCurve.Reference);
                        double fila2 = yMax + dibujo.Mm(18);
                        Crear(Line.CreateBound(new XYZ(x0, fila2, 0), new XYZ(x1, fila2, 0)), total);
                        cuenta++;
                    }
                }
            }
            catch (Exception)
            {
                avisos.Add("no se pudieron crear las cotas de vanos");
            }

            //Canto: linea invisible entre la cara de arriba y la de abajo del tablero, acotada junto al eje
            GraphicsStyle invisible = Category.GetCategory(doc, BuiltInCategory.OST_InvisibleLines)?.GetGraphicsStyle(GraphicsStyleType.Projection);
            foreach (EjeApoyo e in ejes)
            {
                if (!envolvente.En(e.X, out double arriba, out double abajo) || arriba - abajo < dibujo.Corta * 2) continue;
                try
                {
                    double x = e.X + dibujo.Mm(4);
                    DetailCurve canto = dibujo.Linea(new XYZ(x, abajo, 0), new XYZ(x, arriba, 0), invisible);
                    if (canto == null) continue;
                    var referencias = new ReferenceArray();
                    referencias.Append(canto.GeometryCurve.GetEndPointReference(0));
                    referencias.Append(canto.GeometryCurve.GetEndPointReference(1));
                    Crear(Line.CreateBound(new XYZ(x, abajo, 0), new XYZ(x, arriba, 0)), referencias);
                    cuenta++;
                }
                catch (Exception)
                {
                    avisos.Add($"no se pudo acotar el canto en el eje {e.Nombre}");
                }
            }

            return cuenta;
        }

        //Cota de nivel: triangulo con el vertice en el punto y la cota en coordenadas compartidas
        private void CotaNivel(Dibujo dibujo, double x, double y)
        {
            double lado = dibujo.Mm(2.5);
            double alto = lado * Math.Sqrt(3) / 2;
            var vertice = new XYZ(x, y, 0);
            var izquierda = new XYZ(x - lado / 2, y + alto, 0);
            var derecha = new XYZ(x + lado / 2, y + alto, 0);
            dibujo.Linea(vertice, izquierda, null);
            dibujo.Linea(izquierda, derecha, null);
            dibujo.Linea(derecha, vertice, null);
            dibujo.Texto(new XYZ(x + lado / 2 + dibujo.Mm(0.5), y + alto, 0), Elevacion(y).ToString("F3", CultureInfo.InvariantCulture),
                HorizontalTextAlignment.Left, VerticalTextAlignment.Bottom);
        }

        //Cota compartida (metros) de una Y del dibujo, que es la Z del modelo
        private double ElevacionBase => doc.ActiveProjectLocation.GetProjectPosition(XYZ.Zero).Elevation;
        private double Elevacion(double y) => Metros(y + ElevacionBase);
        private double YDeElevacion(double metros) => Pies(metros) - ElevacionBase;

        //Grilla: lineas de nivel con su cota a la izquierda y lineas de PK con su PK abajo. Devuelve la Y del fondo
        private double Grilla(Dibujo dibujo, double xMin, double xMax, double yMin, double yMax, Pk pk, List<string> avisos)
        {
            GraphicsStyle estilo = Estilo(EstiloGrillaSeleccCB);
            double paso = IntervaloNivelTB;
            double eAbajo = Math.Floor(Elevacion(yMin) / paso) * paso;
            double eArriba = Math.Ceiling(Elevacion(yMax) / paso) * paso;
            if ((eArriba - eAbajo) / paso > 200)
            {
                avisos.Add("demasiadas lineas de nivel, aumente el intervalo");
                return yMin - dibujo.Mm(5);
            }

            double fondo = YDeElevacion(eAbajo);
            double tope = YDeElevacion(eArriba);
            double x0 = xMin - dibujo.Mm(5);
            double x1 = xMax + dibujo.Mm(5);

            for (int i = 0; eAbajo + i * paso <= eArriba + 1e-6; i++)
            {
                double e = eAbajo + i * paso;
                double y = YDeElevacion(e);
                dibujo.Linea(new XYZ(x0, y, 0), new XYZ(x1, y, 0), estilo);
                dibujo.Texto(new XYZ(x0 - dibujo.Mm(1.5), y, 0), e.ToString("F2", CultureInfo.InvariantCulture),
                    HorizontalTextAlignment.Right, VerticalTextAlignment.Middle);
            }

            if (pk != null)
            {
                double pkA = Math.Min(pk.En(x0), pk.En(x1));
                double pkB = Math.Max(pk.En(x0), pk.En(x1));
                double intervalo = IntervaloPkTB;
                double primero = Math.Ceiling(pkA / intervalo) * intervalo;
                if ((pkB - primero) / intervalo > 500)
                {
                    avisos.Add("demasiadas lineas de PK, aumente el intervalo");
                    return fondo;
                }

                for (int i = 0; primero + i * intervalo <= pkB + 1e-6; i++)
                {
                    double valor = primero + i * intervalo;
                    double x = pk.X(valor);
                    dibujo.Linea(new XYZ(x, fondo, 0), new XYZ(x, tope, 0), estilo);
                    dibujo.Texto(new XYZ(x, fondo - dibujo.Mm(1.5), 0), Pk.Formato(valor),
                        HorizontalTextAlignment.Right, VerticalTextAlignment.Middle, Math.PI / 2);
                }
            }

            return fondo;
        }

        #endregion
    }

    //Filtro: lineas, ejes (rejillas) y familias o formas directas que pueden ser un eje, como los de SOFiSTiK
    public class FiltroGuia : ISelectionFilter
    {
        public bool AllowElement(Element elem) =>
            elem is CurveElement || elem is Grid || elem is MultiSegmentGrid || elem is FamilyInstance || elem is DirectShape;

        public bool AllowReference(Reference referencia, XYZ punto) => false;
    }

    //Filtro: elementos de modelo con geometria
    public class FiltroCortable : ISelectionFilter
    {
        public bool AllowElement(Element elem) =>
            !(elem is CurveElement) && elem.Category != null && elem.Category.CategoryType == CategoryType.Model;

        public bool AllowReference(Reference referencia, XYZ punto) => false;
    }

    //Filtro: topografia (superficie topografica o toposolido)
    public class FiltroTopografia : ISelectionFilter
    {
        public bool AllowElement(Element elem)
        {
            if (elem.Category == null) return false;
#if REVIT2024_OR_GREATER
            if (elem.Category.Id == new ElementId(BuiltInCategory.OST_Toposolid)) return true;
#endif
            return elem.Category.Id == new ElementId(BuiltInCategory.OST_Topography);
        }

        public bool AllowReference(Reference referencia, XYZ punto) => false;
    }
}
