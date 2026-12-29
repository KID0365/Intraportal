import {
  House, HardDrive, Globe, Music2, BookOpen, Tv, Server, Folder, Image, ShieldCheck,
  NotebookPen, Radio, Camera, Settings, Newspaper, Box, Triangle, Headphones, Film,
  Clapperboard, Monitor, Laptop, Cloud, FileText, ImagePlus, Layers, Router, UserRound,
  Network, Calendar, Clock, KeyRound, Home, Database, CloudDownload, Wifi, Gamepad2,
  Bookmark, Terminal, Code2, Braces, Users, Mail, Inbox, MessageSquare, Wrench,
  Calculator, Cpu, ShoppingBag, BriefcaseBusiness, Heart, Star, Video, Compass, Lightbulb,
  ChartColumn, LockKeyhole, Map, Printer, Smartphone, Sun, Moon, Zap, Castle, BookMarked,
  AudioLines, Telescope, Disc3, Archive, Boxes, type LucideIcon,
} from 'lucide-vue-next'

export const symbols: Record<string,LucideIcon> = {
  home:House, files:Folder, music:Music2, book:BookOpen, tv:Tv, jellyfin:Triangle, server:Server, folder:Folder, image:Image,
  globe:Globe, shield:ShieldCheck, notes:NotebookPen, radio:Radio, camera:Camera, photos:Image, settings:Settings,
  news:Newspaper, box:Box, disk:HardDrive, headphones:Headphones, film:Film, video:Video, cinema:Clapperboard, screen:Monitor,
  laptop:Laptop, cloud:Cloud, document:FileText, gallery:ImagePlus, layers:Layers, router:Router, person:UserRound, network:Network,
  calendar:Calendar, clock:Clock, key:KeyRound, house:Home, database:Database, download:CloudDownload, wifi:Wifi, games:Gamepad2,
  bookmark:Bookmark, terminal:Terminal, code:Code2, braces:Braces, users:Users, mail:Mail, inbox:Inbox, chat:MessageSquare,
  tools:Wrench, calculator:Calculator, cpu:Cpu, shop:ShoppingBag, office:BriefcaseBusiness, heart:Heart, star:Star, compass:Compass,
  light:Lightbulb, chart:ChartColumn, lock:LockKeyhole, map:Map, printer:Printer, phone:Smartphone, sun:Sun, moon:Moon,
  power:Zap, castle:Castle, library:BookMarked, audio:AudioLines, telescope:Telescope, disc:Disc3, archive:Archive, apps:Boxes
}
export const iconNames = Object.keys(symbols)

const colors = [
  ['#868ffa','#6040bd'],['#fa997e','#d84b6c'],['#ed88c1','#953f89'],['#f7ae4b','#c45d1c'],
  ['#4fc6d2','#107c9d'],['#66c9a2','#147b6c'],['#6ebcff','#305ec1'],['#42cbb2','#118599'],
  ['#b8a0ff','#7261c3'],['#9badcc','#465979']
]
export function colorsFor(icon:string) {
  const featured:Record<string,number> = {jellyfin:0,photos:1,music:2,book:3,radio:4,news:5,files:6,box:7,notes:8}
  const pair=colors[Object.hasOwn(featured,icon) ? featured[icon] : iconNames.indexOf(icon) % colors.length] ?? colors[6]
  return 'linear-gradient(145deg,'+pair[0]+','+pair[1]+')'
}
