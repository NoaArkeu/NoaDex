"""Rebuild the reference illustration with clean alpha edges for light and dark themes.

Requires Pillow, NumPy and opencv-python. The original source crop is preserved.
"""
from pathlib import Path
import cv2
import numpy as np
from PIL import Image, ImageDraw

root = Path(__file__).resolve().parents[1]
source = Image.open(root/'scripts/assets/garden-companion-source.png').convert('RGB')

# The low-resolution reference has paper-coloured pixels attached to the outlines.
# A colour threshold cannot distinguish these from cream highlights. Trace the middle
# silhouettes explicitly, retaining the original paint inside the subject and props.
contours = [
    # Head, torso, both arms and gown.
    [(93,11),(104,12),(113,16),(119,13),(121,11),(121,20),(126,24),
     (122,29),(123,33),(126,35),(124,38),(126,41),(127,48),(125,56),
     (121,62),(116,66),(108,69),(103,69),(104,75),(108,84),(112,92),
     (118,100),(125,107),(129,112),(129,115),(126,115),(124,113),
     (124,116),(121,114),(119,114),(114,111),(109,106),(105,102),
     (108,112),(112,123),(119,131),(127,136),(136,140),(145,143),
     (150,145),(149,147),(144,149),(140,149),(145,152),(151,156),
     (150,158),(142,158),(137,160),(127,162),(120,165),(113,164),
     (106,163),(100,164),(96,164),(93,161),(87,154),(86,157),
     (84,162),(81,164),(80,159),(78,151),(78,149),(75,153),
     (73,160),(68,159),(62,156),(58,151),(57,146),(59,137),
     (62,127),(67,115),(72,103),(76,94),(71,101),(67,107),
     (62,112),(58,115),(55,115),(55,112),(54,114),(54,112),
     (56,107),(61,101),(66,94),(71,87),(75,80),(76,75),
     (76,72),(82,71),(82,68),(87,65),(81,67),(76,68),
     (72,67),(68,65),(68,63),(73,60),(73,58),(69,54),
     (66,48),(64,40),(64,34),(66,28),(70,23),(77,18),(85,14)],
    # Wooden direction board and its support.
    [(20,82),(25,81),(27,82),(27,87),(40,85),(45,86),(53,93),
     (54,96),(51,100),(47,105),(42,108),(33,110),(34,120),
     (36,139),(33,144),(29,141),(27,112),(13,114),(9,115),
     (8,112),(7,104),(6,96),(7,93),(12,92),(20,90)],
    # Lantern handle, roof, glass and base.
    [(147,97),(147,88),(149,85),(154,82),(158,82),(163,85),
     (166,88),(166,97),(169,99),(170,101),(169,104),(165,106),
     (165,118),(167,122),(168,126),(167,130),(163,132),(157,133),
     (149,132),(145,130),(144,127),(145,123),(148,119),(147,106),
     (142,105),(141,102),(143,100)],
]
scale = 4
traced = Image.new('L',(source.width*scale,source.height*scale))
draw = ImageDraw.Draw(traced)
for polygon in contours: draw.polygon([(round(x*scale),round(y*scale)) for x,y in polygon],fill=255)
# Trace a low, continuous lawn silhouette. Exclude the clipped shrub and the remaining
# paper between the board post and arms rather than preserving the screenshot rectangle.
grass = [(0,141),(12,138),(22,136),(32,134),(38,131),(41,127),
         (44,131),(48,130),(50,134),(56,133),(62,136),(78,138),
         (98,136),(111,128),(121,124),(132,124),(142,126),
         (150,128),(158,129),(168,132),(176,137),(182,143),
         (186,151),(186,176),(170,185),(107,190),(26,190),(0,177)]
draw.polygon([(round(x*scale),round(y*scale)) for x,y in grass],fill=255)
traced = np.asarray(traced)
# The narrow gaps behind the forearms and inside the handle must stay transparent.
holes = Image.new('L',(source.width*scale,source.height*scale))
draw = ImageDraw.Draw(holes)
for polygon in [
    [(149,89),(153,86),(157,86),(162,89),(162,93),(149,93)],
    # Paper behind the arms is an enclosed negative space, not part of the white gown.
    # Follow each arm's inner edge down to the dress outline, preserving the dark ink.
    [(79,83.8),(78.8,88.5),(76,94),(72.5,99.5),(68,105.5),
     (62,112.5),(58.5,115),(61.5,116),(66.2,109),(70.5,102.5),
     (75.2,96),(78.5,90.5),(80,86.5)],
    [(100,79.5),(103.6,85.3),(106,91.5),(109.5,98.5),
     (113.5,105),(122,116),(131,121),(125,124),(119,120),
     (114,114),(109,107.5),(104,101),(100.5,96),(98.5,92.5),
     (96,89),(98.7,85.5)],
]: draw.polygon([(round(x*scale),round(y*scale)) for x,y in polygon],fill=255)
# Widen only the arm cutouts by half a source pixel to remove the
# remaining paper halo. Keep the lantern handle and lawn silhouette unchanged.
hole_mask = np.asarray(holes).copy()
expanded = cv2.dilate(hole_mask, cv2.getStructuringElement(cv2.MORPH_ELLIPSE,(5,5)))
arm_region = np.zeros_like(hole_mask, dtype=bool)
arm_region[78*scale:115*scale, 55*scale:133*scale] = True
hole_mask[arm_region] = expanded[arm_region]
traced=np.where(hole_mask>0,0,traced).astype('uint8')

# Work above the output resolution: contract the paper fringe, then anti-alias the edge.
high = cv2.erode(traced,cv2.getStructuringElement(cv2.MORPH_ELLIPSE,(3,3)))
high = cv2.GaussianBlur(high,(0,0),1.35)
alpha = np.asarray(Image.fromarray(high).resize((372,380),Image.Resampling.LANCZOS)).copy()
y,x = np.mgrid[:380,:372]
fade = np.minimum(np.clip(x/26,0,1)*np.clip((371-x)/26,0,1),np.clip((379-y)/30,0,1))
fade[y<220] = 1
alpha = (alpha*fade).astype('uint8')
output_rgb = np.asarray(source.resize((372,380),Image.Resampling.LANCZOS)).copy()
# Extend interior colours into translucent edge pixels instead of carrying cream paper
# into the new alpha boundary. Leave the opaque drawing and its fine outlines intact.
rr,gg,bb=output_rgb[:,:,0].astype(float),output_rgb[:,:,1].astype(float),output_rgb[:,:,2].astype(float)
paper_fringe=(rr>195)&(gg>185)&(rr-bb>14)&(rr-gg<35)
solid = cv2.erode((alpha>245).astype('uint8'),np.ones((7,7),dtype='uint8'))
distance, nearest = cv2.distanceTransformWithLabels(1-solid,cv2.DIST_L2,5,labelType=cv2.DIST_LABEL_PIXEL)
palette = np.zeros((nearest.max()+1,3),dtype='uint8')
palette[nearest[solid>0]] = output_rgb[solid>0]
edge = (alpha>0) & ((alpha<245)|paper_fringe) & (distance<7)
output_rgb[edge] = palette[nearest[edge]]
output = Image.fromarray(output_rgb).convert('RGBA')
output.putalpha(Image.fromarray(alpha))
# Lossless alpha avoids WebP compression adding new light fringe pixels.
output.save(root/'wwwroot/assets/island/garden-companion-matted.webp',lossless=True,method=6)
print('Saved traced companion artwork (372 x 380, lossless RGBA).')
