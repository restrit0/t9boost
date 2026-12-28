//! Quem transforma uma cena em pontos. Pincel, textos e dispositivo são um só para todas as janelas.

use crate::cena::{Cena, Cor, Lado, Parte};
use std::collections::HashMap;
use windows::Win32::Foundation::{COLORREF, HMODULE, HWND, POINT, RECT, SIZE};
use windows::Win32::Graphics::Direct2D::Common::*;
use windows::Win32::Graphics::Direct2D::*;
use windows::Win32::Graphics::Direct3D::*;
use windows::Win32::Graphics::Direct3D11::*;
use windows::Win32::Graphics::DirectComposition::*;
use windows::Win32::Graphics::DirectWrite::*;
use windows::Win32::Graphics::Dxgi::Common::*;
use windows::Win32::Graphics::Dxgi::IDXGIDevice;
use windows::Win32::Graphics::Gdi::*;
use windows::Win32::UI::WindowsAndMessaging::{ULW_ALPHA, UpdateLayeredWindow};
use windows::core::{Interface, Result, w};
use windows_numerics::{Matrix3x2, Vector2};

/// Fontes já preparadas, por tamanho em décimos, peso e alinhamento.
struct Letras {
    fabrica: IDWriteFactory,
    prontas: HashMap<(u32, bool, bool), IDWriteTextFormat>,
}

impl Letras {
    fn novas() -> Result<Self> {
        Ok(Self { fabrica: unsafe { DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED)? }, prontas: HashMap::new() })
    }

    fn de(&mut self, tamanho: f32, forte: bool, lado: Lado) -> Result<IDWriteTextFormat> {
        let chave = ((tamanho * 10.0) as u32, forte, lado == Lado::Meio);
        if let Some(pronta) = self.prontas.get(&chave) {
            return Ok(pronta.clone());
        }
        let peso = if forte { DWRITE_FONT_WEIGHT_SEMI_BOLD } else { DWRITE_FONT_WEIGHT_NORMAL };
        let nova = unsafe {
            let f = self.fabrica.CreateTextFormat(w!("Segoe UI Variable Text"), None, peso, DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH_NORMAL, tamanho, w!("pt-BR"))?;
            f.SetTextAlignment(if lado == Lado::Meio { DWRITE_TEXT_ALIGNMENT_CENTER } else { DWRITE_TEXT_ALIGNMENT_LEADING })?;
            f.SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP)?;
            f
        };
        self.prontas.insert(chave, nova.clone());
        Ok(nova)
    }
}

fn cor(c: Cor) -> D2D1_COLOR_F {
    D2D1_COLOR_F { r: c.0, g: c.1, b: c.2, a: c.3 }
}

fn retangulo(l: [f32; 4]) -> D2D_RECT_F {
    D2D_RECT_F { left: l[0], top: l[1], right: l[0] + l[2], bottom: l[1] + l[3] }
}

fn desenhar(alvo: &ID2D1RenderTarget, pincel: &ID2D1SolidColorBrush, letras: &mut Letras, cena: &Cena) -> Result<()> {
    unsafe {
        alvo.Clear(Some(&D2D1_COLOR_F::default()));
        alvo.SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE); // O ClearType precisa de um fundo opaco.
        for parte in &cena.partes {
            match parte {
                Parte::Quadro { lugar, raio, cor: c } => {
                    pincel.SetColor(&cor(*c));
                    alvo.FillRoundedRectangle(&D2D1_ROUNDED_RECT { rect: retangulo(*lugar), radiusX: *raio, radiusY: *raio }, pincel);
                }
                Parte::Texto { lugar, tamanho, forte, lado, cor: c, texto } => {
                    pincel.SetColor(&cor(*c));
                    let formato = letras.de(*tamanho, *forte, *lado)?;
                    let letras16: Vec<u16> = texto.encode_utf16().collect();
                    alvo.DrawText(&letras16, &formato, &retangulo(*lugar), pincel, D2D1_DRAW_TEXT_OPTIONS_CLIP, DWRITE_MEASURING_MODE_NATURAL);
                }
                Parte::Linha { pontos, grossura, cor: c } => {
                    pincel.SetColor(&cor(*c));
                    for par in pontos.windows(2) {
                        alvo.DrawLine(Vector2 { X: par[0].0, Y: par[0].1 }, Vector2 { X: par[1].0, Y: par[1].1 }, pincel, *grossura, None);
                    }
                }
            }
        }
    }
    Ok(())
}

fn formato() -> D2D1_PIXEL_FORMAT {
    D2D1_PIXEL_FORMAT { format: DXGI_FORMAT_B8G8R8A8_UNORM, alphaMode: D2D1_ALPHA_MODE_PREMULTIPLIED }
}

/// Uma imagem de trabalho do tamanho da maior janela. O Windows guarda a cópia de cada uma depois de recebê-la.
pub struct Economico {
    alvo: ID2D1DCRenderTarget,
    pincel: ID2D1SolidColorBrush,
    letras: Letras,
    dc: HDC,
    imagem: HBITMAP,
    tamanho: (u32, u32),
}

impl Economico {
    pub fn novo() -> Result<Self> {
        unsafe {
            let fabrica: ID2D1Factory = D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED, None)?;
            let pedido = D2D1_RENDER_TARGET_PROPERTIES { r#type: D2D1_RENDER_TARGET_TYPE_SOFTWARE, pixelFormat: formato(), dpiX: 96.0, dpiY: 96.0, ..Default::default() };
            let alvo = fabrica.CreateDCRenderTarget(&pedido)?;
            let pincel = alvo.CreateSolidColorBrush(&D2D1_COLOR_F::default(), None)?;
            Ok(Self { alvo, pincel, letras: Letras::novas()?, dc: CreateCompatibleDC(None), imagem: HBITMAP::default(), tamanho: (0, 0) })
        }
    }

    pub fn pintar(&mut self, janela: HWND, lugar: (i32, i32), cena: &Cena) -> Result<()> {
        unsafe {
            if cena.largura > self.tamanho.0 || cena.altura > self.tamanho.1 {
                let novo = (cena.largura.max(self.tamanho.0), cena.altura.max(self.tamanho.1));
                let cabeca = BITMAPINFO {
                    bmiHeader: BITMAPINFOHEADER { biSize: size_of::<BITMAPINFOHEADER>() as u32, biWidth: novo.0 as i32, biHeight: -(novo.1 as i32), biPlanes: 1, biBitCount: 32, ..Default::default() },
                    ..Default::default()
                };
                let mut pontos = std::ptr::null_mut();
                let imagem = CreateDIBSection(Some(self.dc), &cabeca, DIB_RGB_COLORS, &mut pontos, None, 0)?;
                SelectObject(self.dc, imagem.into());
                if !self.imagem.is_invalid() {
                    let _ = DeleteObject(self.imagem.into());
                }
                (self.imagem, self.tamanho) = (imagem, novo);
            }
            let (l, a) = (cena.largura as i32, cena.altura as i32);
            self.alvo.BindDC(self.dc, &RECT { left: 0, top: 0, right: l, bottom: a })?;
            self.alvo.BeginDraw();
            let feito = desenhar(&self.alvo, &self.pincel, &mut self.letras, cena);
            self.alvo.EndDraw(None, None)?;
            feito?;
            let mistura = BLENDFUNCTION { BlendOp: AC_SRC_OVER as u8, SourceConstantAlpha: 255, AlphaFormat: AC_SRC_ALPHA as u8, ..Default::default() };
            UpdateLayeredWindow(janela, None, Some(&POINT { x: lugar.0, y: lugar.1 }), Some(&SIZE { cx: l, cy: a }), Some(self.dc), Some(&POINT::default()), COLORREF(0), Some(&mistura), ULW_ALPHA)
        }
    }
}

impl Drop for Economico {
    fn drop(&mut self) {
        unsafe {
            let _ = DeleteDC(self.dc);
            if !self.imagem.is_invalid() {
                let _ = DeleteObject(self.imagem.into());
            }
        }
    }
}

/// O que uma janela tem na placa de vídeo. Sai junto com ela.
pub struct Superficie {
    _alvo: IDCompositionTarget,
    _visual: IDCompositionVisual,
    pontos: IDCompositionSurface,
    tamanho: (u32, u32),
}

pub struct Composicao {
    composicao: IDCompositionDevice,
    contexto: ID2D1DeviceContext,
    pincel: ID2D1SolidColorBrush,
    letras: Letras,
    _video: ID3D11Device,
}

impl Composicao {
    pub fn novo() -> Result<Self> {
        unsafe {
            let mut video: Option<ID3D11Device> = None;
            for tipo in [D3D_DRIVER_TYPE_HARDWARE, D3D_DRIVER_TYPE_WARP] {
                if D3D11CreateDevice(None, tipo, HMODULE::default(), D3D11_CREATE_DEVICE_BGRA_SUPPORT, None, D3D11_SDK_VERSION, Some(&mut video), None, None).is_ok() {
                    break;
                }
            }
            let video = video.ok_or_else(|| windows::core::Error::from_hresult(windows::Win32::Foundation::E_FAIL))?;
            let dxgi: IDXGIDevice = video.cast()?;
            let dispositivo = D2D1CreateDevice(&dxgi, None)?;
            let contexto = dispositivo.CreateDeviceContext(D2D1_DEVICE_CONTEXT_OPTIONS_NONE)?;
            let pincel = contexto.CreateSolidColorBrush(&D2D1_COLOR_F::default(), None)?;
            let composicao: IDCompositionDevice = DCompositionCreateDevice(&dxgi)?;
            Ok(Self { composicao, contexto, pincel, letras: Letras::novas()?, _video: video })
        }
    }

    pub fn pintar(&mut self, janela: HWND, superficie: &mut Option<Superficie>, cena: &Cena) -> Result<()> {
        unsafe {
            if superficie.as_ref().is_none_or(|s| s.tamanho != (cena.largura, cena.altura)) {
                *superficie = None; // Uma janela só aceita um alvo por vez.
                let alvo = self.composicao.CreateTargetForHwnd(janela, true)?;
                let visual = self.composicao.CreateVisual()?;
                let pontos = self.composicao.CreateSurface(cena.largura, cena.altura, DXGI_FORMAT_B8G8R8A8_UNORM, DXGI_ALPHA_MODE_PREMULTIPLIED)?;
                visual.SetContent(&pontos)?;
                alvo.SetRoot(&visual)?;
                *superficie = Some(Superficie { _alvo: alvo, _visual: visual, pontos, tamanho: (cena.largura, cena.altura) });
            }
            let Some(s) = superficie else { return Ok(()) };
            let mut lugar = POINT::default();
            let folha: windows::Win32::Graphics::Dxgi::IDXGISurface = s.pontos.BeginDraw(None, &mut lugar)?;
            let pedido = D2D1_BITMAP_PROPERTIES1 { pixelFormat: formato(), dpiX: 96.0, dpiY: 96.0, bitmapOptions: D2D1_BITMAP_OPTIONS_TARGET | D2D1_BITMAP_OPTIONS_CANNOT_DRAW, ..Default::default() };
            let imagem = self.contexto.CreateBitmapFromDxgiSurface(&folha, Some(&pedido))?;
            self.contexto.SetTarget(&imagem);
            self.contexto.BeginDraw();
            self.contexto.SetTransform(&Matrix3x2::translation(lugar.x as f32, lugar.y as f32));
            // A folha é compartilhada com outras janelas: limpar e desenhar só na parte desta.
            self.contexto.PushAxisAlignedClip(&retangulo([0.0, 0.0, cena.largura as f32, cena.altura as f32]), D2D1_ANTIALIAS_MODE_ALIASED);
            let feito = desenhar(&self.contexto, &self.pincel, &mut self.letras, cena);
            self.contexto.PopAxisAlignedClip();
            self.contexto.EndDraw(None, None)?;
            self.contexto.SetTarget(None);
            s.pontos.EndDraw()?;
            feito?;
            self.composicao.Commit()
        }
    }
}
