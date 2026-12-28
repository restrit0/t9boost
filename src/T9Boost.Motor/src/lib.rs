//! Um motor para todas as janelas flutuantes: uma linha de execução, um conjunto de recursos gráficos e nenhum laço de desenho.
//! Nada é desenhado sem uma cena nova em uma janela à vista.
#![cfg(windows)]
#![allow(clippy::missing_safety_doc)]

pub mod cena;
mod pintor;

use cena::{Cena, Cor};
use pintor::{Composicao, Economico};
use std::collections::BTreeMap;
use windows::Win32::Foundation::{HWND, LPARAM, LRESULT, WPARAM};
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::UI::WindowsAndMessaging::*;
use windows::core::{Result, w};

/// Como os pontos chegam à tela.
#[derive(Clone, Copy, PartialEq, Debug)]
pub enum Modo {
    /// Direct2D pelo processador, em uma única imagem de trabalho para todas as janelas. Não ocupa a placa de vídeo.
    Economico,
    /// Direct2D pela placa de vídeo, com DirectComposition.
    Composicao,
}

enum Pintor {
    Economico(Economico),
    Composicao(Composicao),
}

struct Janela {
    handle: HWND,
    lugar: (i32, i32),
    cena: Cena,
    visivel: bool,
    pendente: bool,
    superficie: Option<pintor::Superficie>,
}

pub struct Motor {
    pintor: Pintor,
    janelas: BTreeMap<u32, Janela>,
    proxima: u32,
    /// Quantas vezes algo foi mesmo desenhado.
    pub desenhos: u64,
}

const CLASSE: windows::core::PCWSTR = w!("T9BoostMotor");

unsafe extern "system" fn procedimento(janela: HWND, mensagem: u32, w: WPARAM, l: LPARAM) -> LRESULT {
    match mensagem {
        WM_MOUSEACTIVATE => LRESULT(MA_NOACTIVATE as isize), // Clicar não tira o foco do programa em uso.
        _ => unsafe { DefWindowProcW(janela, mensagem, w, l) },
    }
}

impl Motor {
    pub fn novo(modo: Modo) -> Result<Self> {
        unsafe {
            let modulo = GetModuleHandleW(None)?;
            let classe = WNDCLASSW { lpfnWndProc: Some(procedimento), hInstance: modulo.into(), lpszClassName: CLASSE, ..Default::default() };
            RegisterClassW(&classe); // Repetido, o Windows recusa e o registro anterior continua valendo.
        }
        let pintor = match modo {
            Modo::Economico => Pintor::Economico(Economico::novo()?),
            Modo::Composicao => Pintor::Composicao(Composicao::novo()?),
        };
        Ok(Self { pintor, janelas: BTreeMap::new(), proxima: 1, desenhos: 0 })
    }

    pub fn abrir(&mut self, x: i32, y: i32, cena: Cena) -> Result<u32> {
        let (l, a) = (cena.largura as i32, cena.altura as i32);
        let estilo = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | if matches!(self.pintor, Pintor::Economico(_)) { WS_EX_LAYERED } else { WS_EX_NOREDIRECTIONBITMAP };
        let handle = unsafe { CreateWindowExW(estilo, CLASSE, w!("T9Boost"), WS_POPUP, x, y, l, a, None, None, Some(GetModuleHandleW(None)?.into()), None)? };
        let id = self.proxima;
        self.proxima += 1;
        self.janelas.insert(id, Janela { handle, lugar: (x, y), cena, visivel: true, pendente: true, superficie: None });
        self.pintar(id)?;
        unsafe {
            let _ = SetWindowPos(handle, Some(HWND_TOPMOST), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
        Ok(id)
    }

    /// Mostra uma cena nova. Igual à anterior, não custa nada; escondida, só é guardada.
    pub fn mostrar(&mut self, id: u32, cena: Cena) -> Result<()> {
        let Some(janela) = self.janelas.get_mut(&id) else { return Ok(()) };
        if janela.cena == cena {
            return Ok(());
        }
        janela.cena = cena;
        janela.pendente = true;
        if janela.visivel { self.pintar(id) } else { Ok(()) }
    }

    pub fn visibilidade(&mut self, id: u32, visivel: bool) -> Result<()> {
        let Some(janela) = self.janelas.get_mut(&id) else { return Ok(()) };
        if janela.visivel == visivel {
            return Ok(());
        }
        janela.visivel = visivel;
        let handle = janela.handle;
        if visivel && janela.pendente {
            self.pintar(id)?;
        }
        unsafe {
            let _ = ShowWindow(handle, if visivel { SW_SHOWNOACTIVATE } else { SW_HIDE });
        }
        Ok(())
    }

    pub fn fechar(&mut self, id: u32) {
        if let Some(janela) = self.janelas.remove(&id) {
            drop(janela.superficie);
            unsafe {
                let _ = DestroyWindow(janela.handle);
            }
        }
    }

    fn pintar(&mut self, id: u32) -> Result<()> {
        let Some(janela) = self.janelas.get_mut(&id) else { return Ok(()) };
        match &mut self.pintor {
            Pintor::Economico(p) => p.pintar(janela.handle, janela.lugar, &janela.cena)?,
            Pintor::Composicao(p) => p.pintar(janela.handle, &mut janela.superficie, &janela.cena)?,
        }
        janela.pendente = false;
        self.desenhos += 1;
        Ok(())
    }
}

impl Drop for Motor {
    fn drop(&mut self) {
        for id in self.janelas.keys().copied().collect::<Vec<_>>() {
            self.fechar(id);
        }
    }
}

/// As cores do painel, enquanto o aplicativo não as envia.
pub const TEXTO: Cor = Cor(0.96, 0.96, 0.96, 1.0);
pub const DESTAQUE: Cor = Cor(0.169, 0.549, 1.0, 1.0);
pub const FUNDO: Cor = Cor(0.06, 0.06, 0.07, 0.8);
