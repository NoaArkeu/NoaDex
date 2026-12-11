"""Rebuild the reference illustration with clean alpha edges for light and dark themes.

Requires Pillow, NumPy and opencv-python. The original source crop is preserved.
"""
from pathlib import Path
import cv2
import numpy as np
from PIL import Image, ImageDraw

root = Path(__file__).resolve().parents[1]
source = Image.open(root/'scripts/assets/garden-companion-source.png').convert('RGB')
rgb = np.asarray(source).astype(float)
r, g, b = rgb[:,:,0], rgb[:,:,1], rgb[:,:,2]
paper = (r > 198) & (g > 190) & (r-b > 15) & (r-g < 32) & (g > r-10)

# Limit the original crop so neighbouring text and background flourishes cannot survive.
allowed = Image.new('L', source.size)
ImageDraw.Draw(allowed).polygon([(37,20),(58,4),(119,4),(139,18),(130,61),(139,77),
    (153,64),(181,72),(186,96),(186,176),(170,185),(107,190),(26,190),
    (0,177),(0,120),(11,105),(0,94),(0,79),(32,71),(44,65),(44,44)],fill=255)
background = (paper | (np.asarray(allowed)==0)).astype('uint8')
count, labels, stats, _ = cv2.connectedComponentsWithStats(background,8)
edge_labels = np.unique(np.concatenate([labels[0,:],labels[-1,:],labels[:,0],labels[:,-1]]))
exterior = np.isin(labels,edge_labels[edge_labels!=0])
foreground = (~exterior & (np.asarray(allowed)>0)).astype('uint8')
# The lantern handle encloses a separate piece of the original paper background.
interior = Image.new('L',source.size)
ImageDraw.Draw(interior).polygon([(149,88),(153,85),(157,85),(162,89),(162,92),(149,92)],fill=255)
foreground[np.asarray(interior)>0] = 0
count, labels, stats, _ = cv2.connectedComponentsWithStats(foreground,8)
foreground = (labels == 1 + np.argmax(stats[1:,cv2.CC_STAT_AREA])).astype('uint8')

# Work above the output resolution: contract the paper fringe, then anti-alias the edge.
high = cv2.resize(foreground*255,(source.width*4,source.height*4),interpolation=cv2.INTER_NEAREST)
high = cv2.erode(high,cv2.getStructuringElement(cv2.MORPH_ELLIPSE,(5,5)))
high = cv2.GaussianBlur(high,(0,0),1.5)
alpha = np.asarray(Image.fromarray(high).resize((372,380),Image.Resampling.LANCZOS)).copy()
y,x = np.mgrid[:380,:372]
fade = np.minimum(np.clip(x/26,0,1)*np.clip((371-x)/26,0,1),np.clip((379-y)/30,0,1))
fade[y<220] = 1
alpha = (alpha*fade).astype('uint8')
output_rgb = np.asarray(source.resize((372,380),Image.Resampling.LANCZOS)).copy()
# Extend interior colours into translucent edge pixels instead of carrying cream paper
# into the new alpha boundary. Leave the opaque drawing and its fine outlines intact.
solid = cv2.erode((alpha>245).astype('uint8'),np.ones((3,3),dtype='uint8'))
distance, nearest = cv2.distanceTransformWithLabels(1-solid,cv2.DIST_L2,5,labelType=cv2.DIST_LABEL_PIXEL)
palette = np.zeros((nearest.max()+1,3),dtype='uint8')
palette[nearest[solid>0]] = output_rgb[solid>0]
edge = (alpha>0) & (alpha<245) & (distance<4)
output_rgb[edge] = palette[nearest[edge]]
output = Image.fromarray(output_rgb).convert('RGBA')
output.putalpha(Image.fromarray(alpha))
# Lossless alpha avoids WebP compression adding new light fringe pixels.
output.save(root/'wwwroot/assets/island/garden-companion-clean.webp',lossless=True,method=6)
print('Saved clean companion artwork (372 x 380, lossless RGBA).')
