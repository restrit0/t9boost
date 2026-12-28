//! Mede o motor com as mesmas janelas do T9Boost: o painel e os oito widgets do padrão. Uma medida em JSON por execução.
//! Uso: medir <economico|composicao>
#[cfg(not(windows))]
fn main() {}

#[cfg(windows)]
fn main() -> windows::core::Result<()> {
    medicao::rodar()
}

#[cfg(windows)]
mod medicao {
    use std::time::{Duration, Instant};
    use t9boost_motor::cena::*;
    use t9boost_motor::*;
    use windows::Win32::Foundation::{FILETIME, HWND};
    use windows::Win32::Graphics::Gdi::{GetDC, GetPixel, ReleaseDC};
    use windows::Win32::System::Com::{COINIT_APARTMENTTHREADED, CoInitializeEx};
    use windows::Win32::System::ProcessStatus::*;
    use windows::Win32::System::Threading::*;
    use windows::Win32::UI::WindowsAndMessaging::*;
    use windows::core::Result;

    const CLARO: Cor = Cor(0.7, 0.7, 0.7, 1.0);

    fn memoria() -> f64 {
        let mut c = PROCESS_MEMORY_COUNTERS_EX::default();
        unsafe {
            let _ = GetProcessMemoryInfo(GetCurrentProcess(), (&raw mut c).cast(), size_of::<PROCESS_MEMORY_COUNTERS_EX>() as u32);
        }
        c.PrivateUsage as f64 / 1048576.0
    }

    fn processador() -> f64 {
        let (mut a, mut b, mut nucleo, mut usuario) = Default::default();
        unsafe {
            let _ = GetProcessTimes(GetCurrentProcess(), &mut a, &mut b, &mut nucleo, &mut usuario);
        }
        let s = |t: FILETIME| ((t.dwHighDateTime as u64) << 32 | t.dwLowDateTime as u64) as f64 / 1e7;
        s(nucleo) + s(usuario)
    }

    fn objetos() -> [u32; 2] {
        unsafe { [GetGuiResources(GetCurrentProcess(), GR_GDIOBJECTS), GetGuiResources(GetCurrentProcess(), GR_USEROBJECTS)] }
    }

    /// Deixa o Windows entregar as mensagens sem ocupar o processador.
    fn esperar(tempo: Duration) {
        let fim = Instant::now() + tempo;
        while let Some(falta) = fim.checked_duration_since(Instant::now()) {
            unsafe {
                MsgWaitForMultipleObjects(None, false, falta.as_millis() as u32 + 1, QS_ALLINPUT);
                let mut m = MSG::default();
                while PeekMessageW(&mut m, None, 0, 0, PM_REMOVE).as_bool() {
                    DispatchMessageW(&m);
                }
            }
        }
    }

    fn texto(lugar: [f32; 4], tamanho: f32, forte: bool, cor: Cor, t: String) -> Parte {
        Parte::Texto { lugar, tamanho, forte, lado: Lado::Meio, cor, texto: t }
    }

    fn painel(n: u32) -> Cena {
        let mut partes = vec![Parte::Quadro { lugar: [0.0, 0.0, 352.0, 98.0], raio: 14.0, cor: FUNDO }];
        for (i, (nome, valor, detalhe)) in [("FPS", format!("{}", 180 + n % 7), "5,5 ms".to_string()), ("CPU", format!("{}%", 9 + n % 5), format!("{} °C", 42 + n % 3)), ("GPU", format!("{}%", 30 + n % 9), "55 °C".into()), ("RAM", format!("{}%", 41 + n % 2), "13,1 GB".into())].into_iter().enumerate() {
            let x = 12.0 + i as f32 * 82.0;
            partes.push(texto([x, 28.0, 82.0, 14.0], 10.0, true, CLARO, nome.into()));
            partes.push(texto([x, 40.0, 82.0, 30.0], 22.0, true, if i == 0 { DESTAQUE } else { TEXTO }, valor));
            partes.push(texto([x, 70.0, 82.0, 16.0], 11.0, false, CLARO, detalhe));
        }
        Cena { largura: 352, altura: 98, partes }
    }

    fn widget(qual: u32, n: u32) -> Cena {
        // Metade muda a cada leitura (CPU, memória, placa de vídeo, internet) e metade fica parada (relógio, data, calendário, previsão).
        let n = if qual < 4 { n } else { 0 };
        let mut partes = vec![Parte::Quadro { lugar: [0.0, 0.0, 200.0, 150.0], raio: 18.0, cor: FUNDO }, texto([10.0, 12.0, 180.0, 18.0], 12.0, false, CLARO, format!("Widget {qual}")), texto([10.0, 32.0, 180.0, 50.0], 34.0, true, TEXTO, format!("{}%", 20 + (n * 3 + qual) % 60))];
        if qual < 4 {
            let pontos = (0..60).map(|i| (12.0 + i as f32 * 3.0, 120.0 - ((i + n) * 7 % 23) as f32)).collect();
            partes.push(Parte::Linha { pontos, grossura: 1.5, cor: DESTAQUE });
        }
        Cena { largura: 200, altura: 150, partes }
    }

    fn abrir(motor: &mut Motor) -> Result<Vec<u32>> {
        let mut ids = vec![motor.abrir(20, 20, painel(0))?];
        for i in 0..8 {
            ids.push(motor.abrir(20 + (i % 4) * 215, 140 + (i / 4) * 165, widget(i as u32, 0))?);
        }
        Ok(ids)
    }

    /// Uma leitura a cada segundo no painel e a cada dois nos widgets, como no aplicativo.
    fn uso(motor: &mut Motor, ids: &[u32], segundos: u32) -> Result<f64> {
        let (antes, relogio) = (processador(), Instant::now());
        for n in 1..=segundos {
            esperar(Duration::from_secs(1));
            motor.mostrar(ids[0], painel(n))?;
            if n % 2 == 0 {
                for (i, id) in ids[1..].iter().enumerate() {
                    motor.mostrar(*id, widget(i as u32, n))?;
                }
            }
        }
        let nucleos = std::thread::available_parallelism().map_or(1, |n| n.get()) as f64;
        Ok(100.0 * (processador() - antes) / relogio.elapsed().as_secs_f64() / nucleos)
    }

    pub fn rodar() -> Result<()> {
        let modo = match std::env::args().nth(1).as_deref() {
            Some("composicao") => Modo::Composicao,
            _ => Modo::Economico,
        };
        unsafe { CoInitializeEx(None, COINIT_APARTMENTTHREADED).ok()? };
        let vazio = memoria();
        let relogio = Instant::now();
        let mut motor = Motor::novo(modo)?;
        let ids = abrir(&mut motor)?;
        let abertura = relogio.elapsed().as_secs_f64() * 1000.0;
        esperar(Duration::from_secs(2));
        // Prova de que está na tela: o fundo escuro do painel, lido de volta.
        let (dentro, letras) = unsafe {
            let tela = GetDC(None);
            let dentro = GetPixel(tela, 20 + 176, 20 + 8).0;
            let letras = (0..352).filter(|x| GetPixel(tela, 20 + x, 20 + 56).0 & 0xFF > 150).count();
            ReleaseDC(Some(HWND::default()), tela);
            (dentro, letras)
        };
        let aberto = memoria();
        let antes = motor.desenhos;
        let ativo = uso(&mut motor, &ids, 20)?;
        let desenhos = motor.desenhos - antes;
        let depois = memoria();
        for id in &ids {
            motor.visibilidade(*id, false)?;
        }
        let antes = motor.desenhos;
        let escondido = uso(&mut motor, &ids, 10)?;
        let a_toa = motor.desenhos - antes;
        for id in &ids {
            motor.visibilidade(*id, true)?;
        }
        let relogio = Instant::now();
        for n in 0..300 {
            motor.mostrar(ids[0], painel(n))?;
        }
        let quadro = relogio.elapsed().as_secs_f64() * 1000.0 / 300.0;
        for id in ids {
            motor.fechar(id);
        }
        esperar(Duration::from_millis(500));
        let (memoria_antes, objetos_antes) = (memoria(), objetos());
        for _ in 0..20 {
            for id in abrir(&mut motor)? {
                motor.fechar(id);
            }
            esperar(Duration::from_millis(50));
        }
        esperar(Duration::from_secs(1));
        println!(
            "{{\"modo\":\"{modo:?}\",\"vazio_mb\":{vazio:.1},\"aberto_mb\":{aberto:.1},\"depois_de_20s_mb\":{depois:.1},\"abertura_ms\":{abertura:.1},\"cpu_ativo_pct\":{ativo:.3},\"cpu_escondido_pct\":{escondido:.3},\"desenhos_20s\":{desenhos},\"desenhos_escondido\":{a_toa},\"quadro_ms\":{quadro:.3},\"fundo_lido\":\"{dentro:06x}\",\"pontos_de_letra\":{letras},\"vazamento_mb\":{:.2},\"objetos_antes\":{objetos_antes:?},\"objetos_depois\":{:?}}}",
            memoria() - memoria_antes, objetos()
        );
        assert!(letras > 5 && a_toa == 0, "nada na tela ou desenho com tudo escondido");
        Ok(())
    }
}
