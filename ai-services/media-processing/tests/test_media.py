from media import captions, shots
from media.speech import Spoken
from worker import inside_storage
import pytest


def spoken(*lengths):
    result, at = [], 0.5
    for i, length in enumerate(lengths):
        result.append(Spoken("AB"[i % 2], f"Fala número {i}", "", at, at + length))
        at += length + 0.35
    return result


def line(i, visual="Studio", **extra):
    return {"seat": "AB"[i % 2], "visual": visual, "heading": "H", "items": ["a"], **extra}


def test_planos_cobrem_o_video_sem_buracos():
    s = spoken(3, 12, 4, 5)
    result = shots.plan([line(0), line(1), line(2, "Card"), line(3)], s, 40)
    assert result[0].start == 0 and result[-1].end == 40
    assert all(abs(a.end - b.start) < 1e-9 for a, b in zip(result, result[1:]))


def test_fala_longa_muda_de_plano():
    result = shots.plan([line(0), line(1), line(2)], spoken(3, 12, 3), 30)
    assert [r.kind for r in result if r.line == 1] == ["cuB", "wide"]


def test_cena_de_ia_sem_clipe_fica_em_estudio():
    result = shots.plan([line(0), line(1, "Generative"), line(2)], spoken(3, 3, 3), 20)
    assert result[1].kind == "cuB"


def test_legendas_em_ordem_e_com_duas_linhas():
    s = [Spoken("A", "Uma frase bastante longa, que precisa de ser dividida em vários blocos de legenda para se conseguir ler com calma.", "", 1, 9)]
    items = captions.cues(s)
    assert items[0][0] == 1 and abs(items[-1][1] - 9) < 1e-6
    assert all(len(t.split("\n")) <= 2 for _, _, t in items)
    assert captions.srt(items).startswith("1\n00:00:01,000 --> ")


def test_relogio_arredonda_bem():
    assert captions.clock(59.9996, True) == "00:01:00,000"


def test_caminho_nao_sai_do_armazenamento():
    with pytest.raises(ValueError):
        inside_storage("../../etc/passwd")
