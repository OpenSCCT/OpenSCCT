"""Geometry-backed cosmetic regressions: no flat-atlas fallback or cross-material paint."""
from pathlib import Path

import numpy as np
import pytest
from PIL import Image

from svmbuild import cosmetics, skeleton


def test_missing_mesh_fails_instead_of_painting_flat(tmp_path):
    src=tmp_path/'base.png';Image.new('RGBA',(16,16),'gray').save(src)
    with pytest.raises(ValueError,match='without its mesh'):
        cosmetics._paint_job((str(src),str(tmp_path/'out.png'),'woodland','weapon',(16,16),None))
    assert not (tmp_path/'out.png').exists()


def test_paint_preserves_uncovered_texels_and_alpha(monkeypatch):
    from svmbuild import fitted
    mask=np.zeros((8,8),np.float32);mask[2:6,2:6]=1
    monkeypatch.setattr(fitted,'coverage',lambda *args:mask)
    monkeypatch.setattr(fitted,'coordinated_parts',lambda colours,*args:colours)
    monkeypatch.setattr(cosmetics,'pattern_image',lambda *args:np.ones((8,8,3),np.float32))
    original=np.full((8,8,4),63,np.uint8)
    out=cosmetics.paint(original,'woodland','weapon',object())
    np.testing.assert_array_equal(out[mask==0],original[mask==0])
    np.testing.assert_array_equal(out[...,3],original[...,3])
    assert np.any(out[mask==1,:3]!=original[mask==1,:3])


def test_fitted_tints_match_existing_account_colours(repo_root):
    import re
    catalog=(repo_root/'src/OpenScct.Net/Cosmetics/CosmeticCatalog.cs').read_text()
    table=catalog.split('[] s_tints =',1)[1].split('];',1)[0]
    expected={int(rgb,16) for rgb in re.findall(r'0x([0-9A-Fa-f]{6})',table)}
    assert set(cosmetics._TINT_RGB)==expected
    for package,stem,patterns in cosmetics.TARGETS:
        if stem in ('SPersoTextures_Shadw_agent','SPersoTextures_Shadw_agent_2',
                    'SPersoTextures_DEF_01_A_Body','SWeaponTex_1DEF_01'):
            assert set(cosmetics._TINTS)<=set(patterns)


def test_gear_is_preserved_and_hand_finish_stays_nonmetallic(monkeypatch):
    from svmbuild import fitted
    h=w=32
    group=np.full((h,w),skeleton.TORSO)
    group[:4]=skeleton.HAND_L
    monkeypatch.setattr(skeleton,'bake',lambda *args:{'cover':np.ones((h,w),bool),'group':group})
    original=np.full((h,w,4),128,np.uint8)
    from types import SimpleNamespace
    mesh=SimpleNamespace(joints={})
    mask=fitted.coverage(original,mesh,'SPersoTextures_Shadw_agent','woodland')
    assert np.all(mask[:4]==1)
    lighting=fitted.coverage(original,mesh,'SPersoTextures_Shadw_agent','woodland',lighting=True)
    assert np.all(lighting[:4]==0)
    assert mask[20,20]==0  # equipment atlas region, independent of skinning weights
    assert mask[10,10]>0   # garment panel is paintable


def test_boot_shaft_is_included_even_when_weighted_to_calf():
    from types import SimpleNamespace
    from svmbuild.fitted import secondary_parts
    mesh=SimpleNamespace(joints={'B L Foot':np.array([0,.1,0]),'B L Calf':np.array([0,.6,0])})
    layout={'cover':np.ones((1,3),bool),'group':np.array([[skeleton.FOOT_L,skeleton.LEG_L,skeleton.LEG_L]]),
            'P':np.array([[[0,.05,0],[0,.3,0],[0,.55,0]]])}
    np.testing.assert_array_equal(secondary_parts(mesh,layout)[skeleton.FOOT_L],[[True,True,False]])


def test_secondary_rebake_matches_full_bake(tmp_path, monkeypatch):
    from svmbuild import cosmetic_art, fitted
    y,x=np.mgrid[:64,:64].astype(np.float32)/63
    art=np.stack([.2+.7*x,.15+.6*y,.08+.1*x],-1)
    monkeypatch.setattr(cosmetic_art,'load',lambda pattern:art)
    # A flat gun-sized plate under a retail gun's texture name: its low edge is the grip frame.
    points=np.array([[0,0,0],[.6,0,0],[.6,.2,0],[0,.2,0]],np.float32)
    groups=np.zeros((4,skeleton._GROUPS),np.float32);groups[:,skeleton.TORSO]=1
    class Plate:pass  # hashable, as the fitted-gun cache needs
    mesh=Plate()
    vars(mesh).update(pos=points,nrm=np.tile(np.array([[0,0,1]],np.float32),(4,1)),
                         uv=np.array([[0,1],[1,1],[1,0],[0,0]],np.float32),groups=groups,joints={},
                         tris={'SWeaponTex_M160':[np.array([[0,1,2],[0,2,3]])]})
    monkeypatch.setattr(fitted,'load_mesh',lambda *args:mesh)
    src=tmp_path/'SWeaponTex_M160.png';Image.new('RGBA',(64,64),(120,110,100,255)).save(src)
    model=tmp_path/'M160.glb';model.write_bytes(b'mesh')
    job=(str(src),str(tmp_path/'gold.png'),'golden','SWeaponTex_M160',(64,64),str(model))
    cosmetics._paint_job(job)
    before=np.array(Image.open(job[1]))
    assert np.any(before[...,:3]!=np.array([120,110,100]))
    fitted.refinish_parts(job)
    np.testing.assert_array_equal(np.array(Image.open(job[1])),before)


@pytest.mark.parametrize('pattern',['woodland','galaxy','inferno'])
def test_head_boots_and_gloves_receive_a_motif_not_a_solid_colour(monkeypatch,pattern):
    from types import SimpleNamespace
    from svmbuild.fitted import coordinated_parts
    from svmbuild import cosmetic_art
    size=48
    y,x=np.mgrid[:size,:size].astype(np.float32)/(size-1)
    monkeypatch.setattr(cosmetic_art,'load',lambda pattern:np.stack([x,y,1-x],-1))
    points=np.stack([x,y,np.zeros_like(x)],-1)
    group=np.where(y>.66,skeleton.HEAD,np.where(y<.33,skeleton.FOOT_L,skeleton.HAND_L))
    normal=np.zeros_like(points);normal[...,2]=1
    layout={'cover':np.ones((size,size),bool),'group':group,'P':points,'N':normal}
    monkeypatch.setattr(skeleton,'bake',lambda *args:layout)
    retail=np.full((size,size,4),128,np.uint8)
    out=coordinated_parts(np.zeros((size,size,3),np.float32),retail,SimpleNamespace(joints={}),
                          'SPersoTextures_Shadw_agent',pattern)
    for part in (skeleton.HEAD,skeleton.FOOT_L,skeleton.HAND_L):
        pixels=out[group==part]
        chroma=pixels/np.maximum(pixels.sum(1,keepdims=True),1e-6)
        assert chroma.std(0).max()>.02, (pattern,part,'solid colour substituted for motif')
