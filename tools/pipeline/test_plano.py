"""Provas da classificação. Rodam no começo de toda execução do pipeline: python3 -m unittest discover tools/pipeline"""
import json
import subprocess
import unittest
from pathlib import Path

import plano

RAIZ = Path(__file__).resolve().parents[2]
REGRAS = plano.Regras(json.loads((plano.PASTA / "regras.json").read_text(encoding="utf-8")))
ARQUIVOS = subprocess.run(["git", "-c", "core.quotepath=off", "ls-files"], cwd=RAIZ, capture_output=True, text=True, encoding="utf-8", check=True).stdout.splitlines()
TELA = '<Page xmlns="p" xmlns:x="x"><StackPanel Margin="4"><TextBlock Text="Limpar" Foreground="{DynamicResource Texto}"/><Button Content="Ir" Command="{Binding Ir}"/></StackPanel></Page>'


def planejar(*mudancas, fontes=None):
    return plano.planejar(list(mudancas), REGRAS, plano.Dependencias(fontes or {}, REGRAS))


def etapas(p):
    return {e for g in p["glass"] for e in g["etapa"].split(",")}


class Niveis(unittest.TestCase):
    def test_o_que_o_dono_listou_como_critico_e_sempre_completo(self):
        pastas = ["src/T9Boost.Elevated/", "src/T9Boost.Launcher/", "installer/", ".github/", "tools/", "src/T9Boost.Core/Cleaning/", "src/T9Boost.Core/Recovery/", "src/T9Boost.Core/Files/", "src/T9Boost.Core/Fans/",
                  "src/T9Boost.Core/CpuBoost/", "src/T9Boost.Core/Cs2/", "src/T9Boost.Core/Updates/", "src/T9Boost.Core/Persistence/", "src/T9Boost.Core/Programs/", "src/T9Boost.Core/Icons/", "src/T9Boost.Windows/Fans/", "src/T9Boost.Windows/Cs2/",
                  "src/T9Boost.Windows/Icons/", "src/T9Boost.Windows/Cursors/", "tests/instalador/", "tests/glass/"]
        arquivos = ["src/T9Boost.Core/Performance/CpuDriver.cs", "src/T9Boost.Core/Performance/CpuStart.cs", "src/T9Boost.Core/Performance/Thermals.cs", "src/T9Boost.Windows/CpuDriverInstaller.cs", "src/T9Boost.Windows/ThermalSensors.cs", "src/T9Boost.Windows/SensorTask.cs",
                    "src/T9Boost.Windows/Elevation.cs", "src/T9Boost.Windows/PowerSchemes.cs", "src/T9Boost.Windows/StartupManager.cs", "src/T9Boost.Windows/CleaningCoordinator.cs", "src/T9Boost.Windows/RestorePoint.cs", "src/T9Boost.Windows/InstalledPrograms.cs",
                    "src/T9Boost.Windows/StartMenu/StartActions.cs", "src/T9Boost.Windows/Glass/OwnWindhawk.cs", "src/T9Boost.Core/Glass/GlassCatalog.cs", "src/T9Boost.App/Program.cs", "src/T9Boost.App/Services/AppServices.cs", "src/T9Boost.App/Services/FanBoostService.cs",
                    "src/T9Boost.App/Services/CpuTemperatureSetup.cs", "src/T9Boost.App/packages.lock.json", "Directory.Packages.props", "global.json", "nuget.config"]
        for pasta in pastas:
            achados = [a for a in ARQUIVOS if a.startswith(pasta) and not a.endswith(".md")]
            self.assertTrue(achados, pasta)
            arquivos += achados
        for arquivo in arquivos:
            self.assertIn(arquivo, ARQUIVOS)
            self.assertEqual("critico", planejar((arquivo, "a", "b"))["nivel"], arquivo)

    def test_arquivo_desconhecido_testa_tudo(self):
        p = planejar(("pasta/nova.xyz", None, "x"))
        self.assertEqual(("critico", set(REGRAS.grupos["interface"]), set(REGRAS.grupos["windows"])), (p["nivel"], {a for g in p["interface"] for a in g.split(",")}, etapas(p)))
        self.assertEqual(sorted(REGRAS.grupos["windows"] * 2), sorted(e for g in p["glass"] for e in g["etapa"].split(",")))

    def test_dividir_uma_maquina_nao_perde_nem_repete_partes(self):
        self.assertTrue({a for j in REGRAS.juntas for a in j} <= set(REGRAS.todas))
        for grupo in REGRAS.grupos.values():
            self.assertEqual(sorted(grupo), sorted(a for m in REGRAS.maquinas(grupo) for a in m.split(",")))
        self.assertEqual(["menu"], REGRAS.maquinas(["menu"]))

    def test_texto_da_documentacao_e_versao_ficam_no_rapido(self):
        versao = "<Project><Version>{}</Version><Nullable>{}</Nullable></Project>"
        p = planejar(("CHANGELOG.md", "a", "b"), ("docs/ICONES.md", "a", "b"), ("Directory.Build.props", versao.format("1.0.0", "enable"), versao.format("1.0.1", "enable")))
        self.assertEqual(("rapido", ["paginas"], []), (p["nivel"], p["interface"], p["glass"]))
        self.assertEqual("critico", planejar(("Directory.Build.props", versao.format("1.0.0", "enable"), versao.format("1.0.1", "disable")))["nivel"])

    def test_aparencia_de_uma_tela_e_rapida_e_testa_a_propria_tela(self):
        p = planejar(("src/T9Boost.App/Views/FanBoost.xaml", TELA, TELA.replace('Margin="4"', 'Margin="8,0"').replace("Limpar", "Limpar agora").replace("{DynamicResource Texto}", "{DynamicResource Fraco}")))
        self.assertEqual(("rapido", ["paginas", "cpu"]), (p["nivel"], p["interface"]))

    def test_comportamento_de_uma_tela_sobe_o_nivel(self):
        for depois in (TELA.replace("{Binding Ir}", "{Binding Apagar}"), TELA.replace('Text="Limpar"', 'Text="{Binding Nome}"'), TELA.replace("<TextBlock", '<Button Command="{Binding Outro}"/><TextBlock'), TELA.replace('Margin="4"', 'Margin="4" Visibility="Collapsed"'), "<quebrado"):
            self.assertEqual("intermediario", planejar(("src/T9Boost.App/Views/Overview.xaml", TELA, depois))["nivel"], depois)
            self.assertEqual("critico", planejar(("src/T9Boost.App/Views/FanBoost.xaml", TELA, depois))["nivel"], depois)

    def test_menu_e_vidro_sao_intermediarios_e_testam_as_proprias_partes(self):
        menu = planejar(("src/T9Boost.App/StartMenu/StartMenuWindow.cs", "class A { int x = 1; }", "class A { int x = 2; }"))
        self.assertEqual(("intermediario", {"menu"}), (menu["nivel"], etapas(menu)))
        self.assertEqual({"windows-2025", "windows-11-arm"}, {g["maquina"] for g in menu["glass"]})
        vidro = planejar(("src/T9Boost.Windows/Glass/FolderWindows.cs", "class A { int x = 1; }", "class A { int x = 2; }"))
        self.assertEqual("intermediario", vidro["nivel"])
        self.assertEqual(set(REGRAS.grupos["windows"]), etapas(vidro))

    def test_o_nivel_e_o_do_arquivo_mais_arriscado(self):
        self.assertEqual("critico", planejar(("docs/ICONES.md", "a", "b"), ("src/T9Boost.Core/Files/PathGuard.cs", "a", "b"))["nivel"])

    def test_apagar_ou_criar_uma_tela_nao_e_so_aparencia(self):
        self.assertNotEqual("rapido", planejar(("src/T9Boost.App/Views/Overview.xaml", TELA, None))["nivel"])
        self.assertNotEqual("rapido", planejar(("src/T9Boost.App/Views/Overview.xaml", None, TELA))["nivel"])


class Textos(unittest.TestCase):
    def test_so_a_frase_mudou(self):
        self.assertTrue(plano.so_texto('var a = "Tudo certo por aqui"; // x', 'var a = "Tudo em ordem por aqui"; // y'))
        self.assertTrue(plano.so_texto('F($"Liberou {Format.Size(n)} agora")', 'F($"Foram liberados {Format.Size(n)} agora")'))

    def test_o_que_parece_texto_mas_muda_o_programa(self):
        for antes, depois in (
            ('A("Glass")', 'A("Icons")'), (r'A(@"C:\Temp pasta")', r'A(@"C:\Users pasta")'), ('A("abc def.exe")', 'A("abc xyz.exe")'), ('A("--modo um")', 'A("/modo um")'),
            ('F($"São {a} itens")', 'F($"São {b} itens")'), ('F("um texto", 1)', 'F("um texto", 2)'), ('A("um texto")', 'A("um texto" + x)'), ('A("""um texto""")', 'A("""outro texto""")'),
            ('F($"São {G("a b")} itens")', 'F($"São {G("a c")} itens")'), ("A('a')", "A('b')"),
        ):
            self.assertFalse(plano.so_texto(antes, depois), (antes, depois))

    def test_aspas_e_comentarios_nao_confundem(self):
        codigo, textos = plano.separar("""a('"'); b("x // y"); /* "z" */ c(@"q""r"); d("\\"s");""")
        self.assertEqual(["x // y", 'q""r', '\\"s'], textos)
        self.assertNotIn("z", codigo)

    def test_texto_so_e_rapido_na_interface(self):
        antes, depois = 'class A { string b = "Nada para fazer"; }', 'class A { string b = "Nada a fazer"; }'
        self.assertEqual("rapido", planejar(("src/T9Boost.App/ViewModels/CleaningViewModel.cs", antes, depois))["nivel"])
        self.assertEqual("critico", planejar(("src/T9Boost.Core/Cleaning/CleaningCatalog.cs", antes, depois))["nivel"])


class Dependentes(unittest.TestCase):
    FONTES = {
        "src/T9Boost.Core/Widgets/Weather.cs": "public sealed record Weather(int T);",
        "src/T9Boost.App/Widgets/WidgetWindow.cs": "class WidgetWindow { Weather w; }",
        "src/T9Boost.App/StartMenu/StartMenuModel.cs": "class StartMenuModel { WidgetWindow w; }",
        "src/T9Boost.Core/Cursors/CursorArt.cs": "public static class CursorArt { private struct Area { } }",
        "src/T9Boost.Core/Cursors/CursorManager.cs": "public class CursorManager { void A() => CursorArt.Draw(); }",
        "src/T9Boost.Core/Files/PathGuard.cs": "public class PathGuard { Area a; string b = \"Weather\"; // Weather\n }",
        "src/T9Boost.App/Services/AppServices.cs": "class AppServices { WidgetWindow w; CursorManager c; }",
    }

    def test_quem_usa_entra_no_plano_mesmo_de_longe(self):
        p = planejar(("src/T9Boost.Core/Widgets/Weather.cs", "x", self.FONTES["src/T9Boost.Core/Widgets/Weather.cs"]), fontes=self.FONTES)
        self.assertEqual(("intermediario", ["paginas", "personalizacao"], {"menu"}), (p["nivel"], p["interface"], etapas(p)))

    def test_mudanca_simples_usada_por_um_componente_critico_sobe_para_o_completo(self):
        p = planejar(("src/T9Boost.Core/Cursors/CursorArt.cs", "x", self.FONTES["src/T9Boost.Core/Cursors/CursorArt.cs"]), fontes=self.FONTES)
        self.assertEqual("critico", p["nivel"])
        self.assertIn("CursorManager.cs usa", p["motivos"][-1])

    def test_tela_de_area_critica_que_usa_um_desenho_e_testada_sem_subir_o_nivel(self):
        fontes = {"src/T9Boost.App/Controls/Charts.cs": "class Sparkline { int x; }", "src/T9Boost.App/Views/CpuBoost.xaml": "<Page><c:Sparkline/></Page>", "src/T9Boost.App/ViewModels/Cs2BoostViewModel.cs": "class Cs2BoostViewModel { Sparkline s; }"}
        p = planejar(("src/T9Boost.App/Controls/Charts.cs", "class Sparkline { }", fontes["src/T9Boost.App/Controls/Charts.cs"]), fontes=fontes)
        self.assertEqual(("intermediario", {"paginas", "cpu", "cs2"}), (p["nivel"], {a for g in p["interface"] for a in g.split(",")}))


class Projeto(unittest.TestCase):
    def test_toda_regra_ainda_encontra_um_arquivo(self):
        for regra in REGRAS.regras:
            for padrao in regra["arquivos"]:
                self.assertTrue(any(plano.combina(a, [padrao]) for a in ARQUIVOS), f"{padrao} não existe mais: o arquivo novo cairia em outra regra.")
            self.assertTrue(regra["nivel"] in ("rapido", "visual", "intermediario", "critico") and regra.get("senao", "critico") in ("intermediario", "critico"))
            self.assertTrue(REGRAS.areas(regra) <= set(REGRAS.todas), regra)

    def test_as_partes_existem_nos_testes_do_aplicativo(self):
        autoteste = (RAIZ / "src/T9Boost.App/SelfTest.cs").read_text(encoding="utf-8")
        for grupo in REGRAS.grupos["interface"]:
            self.assertIn(f'("{grupo}", ', autoteste)
        for etapa in REGRAS.grupos["windows"]:
            self.assertIn(f"'{etapa}'", (RAIZ / "tests/glass/Testar-WindowsGlass.ps1").read_text(encoding="utf-8"))
        # Um grupo novo no aplicativo que o pipeline não conheça nunca rodaria.
        import re
        grupos = set(re.findall(r'\("(\w+)", "[^"]+", ', autoteste))
        self.assertEqual(set(REGRAS.grupos["interface"]), grupos)

    def test_telas_de_verdade_sao_lidas(self):
        for arquivo in ARQUIVOS:
            if arquivo.endswith(".xaml"):
                self.assertTrue(plano.partes_funcionais((RAIZ / arquivo).read_text(encoding="utf-8-sig")), arquivo)


if __name__ == "__main__":
    unittest.main()
